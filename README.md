# GameFuse SDK for Unity (C#)

Use GameFuse in your Unity game: sign up and sign in, player data, store, credits, friends, groups, chat, leaderboards, game rounds, realtime multiplayer, P2P Multiplayer and error reports. One package, one namespace (`GameFuse`), no prefab or component to place in a scene.

You need a free GameFuse account and a game on [gamefuse.co](https://gamefuse.co). Full docs: [docs.gamefuse.co](https://docs.gamefuse.co/C%23%20Unity%203D/getting%20started/).

## Install

Needs Unity 6.3 LTS (6000.3) or newer.

1. In Unity, open **Window > Package Manager**.
2. Press **+** and choose **Add package from git URL**.
3. Paste this and press **Add**:

```text
https://github.com/GameFuseCo/game-fuse-cs.git?path=com.gamefuse.sdk
```

Unity adds the Newtonsoft Json package it depends on by itself.

## Set your Game ID and API key

Either make a settings file:

1. **Assets > Create > GameFuse > Settings**
2. Name it `GameFuseSettings` and put it in a folder named `Resources`.
3. Enter your Game ID and Game API Key from the GameFuse dashboard.

Or set them from code, once at start:

```csharp
using GameFuse.Config;

GameFuseSettings.Configure("Your Game ID", "Your Game API Key");
```

## Sign up and sign in

```csharp
using System;
using GameFuse;
using UnityEngine;

public class Hello : MonoBehaviour
{
    async void Start()
    {
        try
        {
            GameFuseUser user = await GameFuseUser.SignInAsync("player@example.com", "password123");
            // or: await GameFuseUser.SignUpAsync("player@example.com", "password123", "player1");

            Debug.Log("Signed in as " + user.Username);

            await user.AddCreditsAsync(50);
            await user.AddScoreAsync(10);
            await user.SetUserAttributeAsync("paddleColor", "green");
            await user.SubmitLeaderboardEntryAsync("Wins", 21);
        }
        catch (Exception e)
        {
            Debug.LogError("GameFuse call failed: " + e.Message);
        }
    }
}
```

The signed-in player is also in `GameFuseUser.CurrentUser`. Every call is `async` and throws on failure (`GameFuseApiException` when GameFuse refuses the request). The exception's `Message` is the text GameFuse sent (for example `Invalid email or password`), `StatusCode` is the HTTP status and `ResponseBody` is the answer as it came.

Store, friends, groups, chat and game rounds are methods on `GameFuseUser` too. See the [class methods page](https://docs.gamefuse.co/C%23%20Unity%203D/class%20methods/).

## Sign in with Steam

Players of a Steam game can sign in with their Steam account: no email and no password.

Before you start:

- Put your **Steam App ID** and **Steam Web API key** in the **Steam Integration** tab of your game's page in the GameFuse dashboard. The key must be a **Steamworks publisher Web API key** (Steamworks > Users & Permissions > Manage Groups > your group > Create WebAPI Key). A key from steamcommunity.com/dev/apikey does not work.
- Test with your own App ID. Valve's test App ID 480 (Spacewar) does not work: you have no publisher key for it.
- Steam must be running, and Steamworks must be initialised before you ask for a ticket. With [Steamworks.NET](https://steamworks.github.io/) that means its `SteamManager` object is in the scene and `SteamManager.Initialized` is `true`.

The SDK does not include Steamworks. Your game asks Steam for a ticket and gives it to the SDK as hex text. Ask Steam for a new ticket for each sign-in and send it straight away. With Steamworks.NET:

```csharp
using System;
using GameFuse;
using GameFuse.Exceptions;
using Steamworks;
using UnityEngine;

public class SteamSignIn : MonoBehaviour
{
    Callback<GetTicketForWebApiResponse_t> ticketCallback;
    HAuthTicket handle;

    void Start()
    {
        if (!SteamManager.Initialized)
        {
            Debug.LogError("Steam is not running, or Steamworks is not initialised.");
            return;
        }

        // Steam answers in OnTicket below. Keep the callback in a field so it is not thrown away.
        ticketCallback = Callback<GetTicketForWebApiResponse_t>.Create(OnTicket);
        handle = SteamUser.GetAuthTicketForWebApi("gamefuse");
    }

    async void OnTicket(GetTicketForWebApiResponse_t response)
    {
        if (response.m_eResult != EResult.k_EResultOK)
        {
            Debug.LogError("Steam gave no ticket: " + response.m_eResult);
            return;
        }

        try
        {
            // m_rgubTicket is longer than the ticket: only the first m_cubTicket bytes count.
            string ticket = GameFuseSteam.TicketToHex(response.m_rgubTicket, response.m_cubTicket);

            GameFuseUser user = await GameFuseUser.SignInWithSteamAsync(ticket);
            Debug.Log("Signed in as " + user.Username + " (Steam name " + user.SteamName + ", Steam ID " + user.SteamId + ")");

            // The player's Steam friends who also play this game.
            var steamFriends = await user.GetSteamFriendsAsync();
            if (steamFriends.SteamFriendsPrivate) Debug.Log("This player's Steam friends list is private.");
            foreach (var friend in steamFriends.SteamFriends)
            {
                Debug.Log(friend.SteamName + " plays too, as " + friend.Username);
            }
        }
        catch (GameFuseApiException e)
        {
            // e.ApiErrorCode is a short code that stays the same, e.Message is the text for people.
            Debug.LogError("Steam sign-in failed (" + e.ApiErrorCode + "): " + e.Message);
        }
        catch (Exception e)
        {
            Debug.LogError("Steam sign-in failed: " + e.Message);
        }
        finally
        {
            // GameFuse has answered: the ticket is no longer needed.
            SteamUser.CancelAuthTicket(handle);
        }
    }
}
```

The player is made on the first sign-in. After that the player is signed in the same way as with `SignInAsync`: `GameFuseUser.CurrentUser` is set and every other call works.

- `SignInWithSteamAsync` gives the player's full data, like `SignInAsync`: credits, score, attributes, store items, friends and groups are filled without another call.
- `Email` is empty (`""`) for a player made by Steam sign-in.
- A Steam sign-in does not replace the player's token. A player who signs in on a second machine stays signed in on the first.
- If you pass another word than `"gamefuse"` to `GetAuthTicketForWebApi`, pass the same word as the second argument: `SignInWithSteamAsync(ticket, "myword")`.

### Steam fields on players

- `IsSteamUser` is `true` for a player with a Steam account. It is on `GameFuseUser` and on every other player the SDK gives you (`User`, `Friend`, `FriendRequest`, `UserRankInfo`).
- `SteamId` is only filled for the signed-in player and for the players in `GetSteamFriendsAsync().SteamFriends`. Every other player (friends, friend requests, chat and group members, users you look up) has `SteamName` and `SteamAvatarUrl` only, and `SteamId` is `null`.
- All three are `null` for a player with no Steam account.

### Players who already have an email account

For a game that had email players before it added Steam, link the Steam account to the player once. Sign the player in by email one time, then call `LinkSteamAsync` with a new ticket. From then on the same player signs in with Steam:

```csharp
GameFuseUser user = await GameFuseUser.SignInAsync(email, password);
// Get a new ticket from Steam as above, then:
await user.LinkSteamAsync(ticket);
Debug.Log(user.IsSteamUser + " " + user.SteamName); // True and the Steam name
```

`LinkSteamAsync` throws a `GameFuseApiException` with `StatusCode` 409 when the link cannot be made. `ApiErrorCode` is `steam_already_linked` when that Steam account already has another player in this game, and `player_already_linked` when this player is linked to a different Steam account.

### Steam friends

`GetSteamFriendsAsync()` gives the player's Steam friends who also play your game, 200 at most.

- `SteamFriendsUnavailable` says why there is no list: `"not_steam_player"` (the signed-in player has no Steam account) or `"steam_not_set_up"` (the game has no Steam keys on the dashboard). The list is empty in both cases. It is `null` when there is a list.
- When the player's Steam friends list is private, the list is empty and `SteamFriendsPrivate` is `true`.
- The answer is kept for 60 seconds: a call within that time gives the same answer and sends nothing. Calls made while a request is on its way share that request. `GetSteamFriendsAsync(force: true)` asks GameFuse anyway. GameFuse itself keeps the list for 5 minutes, and takes 12 of these calls a minute per player.
- The kept answer is dropped when the player signs out, when another player signs in, and after `LinkSteamAsync`.

### When a Steam call fails

The calls throw `GameFuseApiException`. `Message` is the text GameFuse sent, `StatusCode` the HTTP status, and `ApiErrorCode` a short code that stays the same when the text changes. The codes are also constants in `GameFuseSteam.ErrorCodes`.

| `ApiErrorCode` | Status | Meaning |
| --- | --- | --- |
| `game_not_found` | 404 | The Game ID or Game API Key is wrong. |
| `game_disabled` | 402 | The game is disabled. Check the GameFuse dashboard. |
| `steam_not_set_up` | 422 | The game has no Steam App ID and Web API key on the dashboard. |
| `steam_bad_ticket_format` | 422 | The ticket is not hex text. Use `GameFuseSteam.TicketToHex`. |
| `steam_bad_identity` | 422 | The identity is not one Steam takes. |
| `steam_key_refused` | 422 | Steam refused the game's Web API key. It must be a Steamworks publisher key. |
| `steam_ticket_refused` | 401 | Steam refused the ticket. The exception is a `GameFuseNotAuthenticatedException`. |
| `steam_ticket_reused` | 401 | GameFuse has already had this ticket. Ask Steam for a new one. |
| `steam_busy` | 503 | Too many Steam calls are running. Try again later. |
| `steam_unavailable` | 503 | Steam could not be reached. Try again later. |
| `steam_already_linked` | 409 | `LinkSteamAsync`: that Steam account already has another player in this game. |
| `player_already_linked` | 409 | `LinkSteamAsync`: this player is linked to a different Steam account. |

After a 503 answer the SDK does not send `GetSteamFriendsAsync` or `LinkSteamAsync` again by itself. `RetryAfterSeconds` on the exception is the number of seconds GameFuse asks you to wait (`null` when it gave none). After too many calls the status is 429, `Message` is plain text and `ApiErrorCode` is `null`.

## Your game's name and game variables

No player has to be signed in for these:

```csharp
using GameFuse;

var game = await GameFuseGame.GetAsync();               // game.Id, game.Name, game.Description, game.Variables
var variables = await GameFuseGame.GetVariablesAsync(); // the keys and values from the Game Variables tab
Debug.Log(game.Name + ": " + variables.Count + " game variables");
```

## Realtime multiplayer

```csharp
using System.Collections.Generic;
using GameFuse;
using UnityEngine;

public class Match : MonoBehaviour
{
    GameFuseRoom room;

    async void Start()
    {
        GameFuseMultiplayer mp = GameFuseMultiplayerUnity.Create();   // plays as the signed-in user, if any
        if (!mp.IsSignedIn) await mp.SignInAsGuest();                 // otherwise as a guest

        room = await mp.JoinQueue("1v1", new Dictionary<string, object> { { "clientVersion", "1" } });
        room.OnMessage((type, data) => Debug.Log("Got " + type));
        room.Send("move", new Dictionary<string, object> { { "x", 1 } });
    }
}
```

Works on desktop, mobile, the editor and WebGL. See the [Unity C# client reference](https://docs.gamefuse.co/Multiplayer/unity%20c%23%20client/) and the [Pong example](https://docs.gamefuse.co/C%23%20Unity%203D/multiplayer%20pong%20example/).

## P2P Multiplayer

GameFuse matches the players and makes the game round. The players then send game data straight to each other. One player's game is the host; the others talk only to the host. You upload no room code, and there is no multiplayer server to pay for.

Choose **P2P** on your game's **Multiplayer** tab. Then add Unity's WebRTC package, which makes the connections between players: in the Package Manager press **+**, choose **Add package by name** and enter `com.unity.webrtc`. WebGL builds do not need it (the browser makes the connections), and neither does a game set to **relay**.

```csharp
using System.Collections.Generic;
using GameFuse;
using UnityEngine;

public class Duel : MonoBehaviour
{
    GameFuseP2PSession session;

    async void Start()
    {
        GameFuseP2PMultiplayer p2p = GameFuseP2PMultiplayerUnity.Create();   // plays as the signed-in user, if any
        if (!p2p.IsSignedIn) await p2p.SignInAsGuest();                      // otherwise as a guest

        session = await p2p.JoinQueue("1v1", maxPlayers: 2, clientVersion: "1");
        session.OnPlayers(players => Debug.Log(players.Count + " players"));
        session.OnMessage((type, data, from) =>
        {
            // Only the host changes the shared state; every player gets the change.
            if (session.IsHost && type == "score") session.UpdateState(new Dictionary<string, object> { { "score", data } });
        });
        session.OnState((state, patch) => Debug.Log("Score: " + (state.ContainsKey("score") ? state["score"] : 0)));
        session.OnClosed((reason, detail) => Debug.Log("Closed: " + reason));

        session.Send("score", 3);   // to the host
    }
}
```

Make the client with `GameFuseP2PMultiplayerUnity.Create()` (it reads `GameFuseSettings`), then:

| `GameFuseP2PMultiplayer` | |
|---|---|
| `SignInAsGuest()`, `UseToken(authenticationToken)` | Play as a guest, or as a signed-in player. `Create()` already uses the signed-in `GameFuseUser`. |
| `JoinQueue(queue, maxPlayers, clientVersion, options)` | Join the oldest waiting session of this queue, or start one and wait. No room code. |
| `CreateRoom(maxPlayers, options)`, `JoinRoom(code, options)` | A private session: share `session.Code` with friends. |
| `LeaveQueue()` | Stop waiting in a queue. |

| `GameFuseP2PSession` | |
|---|---|
| `Code`, `Transport`, `Me`, `Players`, `Host`, `IsHost`, `State`, `Round` | The session's code, `"direct"` or `"relay"`, you, everyone, the host player, whether you are the host, the shared state, the game round GameFuse made. |
| `Send(type, data)`, `SendTo(playerId, type, data)`, `Broadcast(type, data)` | A message to the host, to one player, to everyone else. Data is anything JSON can hold, up to 48 KB. |
| `SetState(state)`, `UpdateState(patch)` | Host only: replace the shared state, or change part of it (a `null` value removes a key). |
| `Lock()`, `Kick(playerId, reason)`, `End(results, metadata)` | Host only: let nobody else join, remove a player, end the session and save each player's score and place to their game round. |
| `Leave()` | Leave. If you were the host, another player becomes the host and keeps the state. |
| `OnPlayers`, `OnHost`, `OnMessage`, `OnState`, `OnRound`, `OnReconnecting`, `OnReconnected`, `OnConnectFailed`, `OnClosed` | Events. Each returns an `Action` that removes the listener. `OnClosed` gives `"ended"`, `"kicked"`, `"left"`, `"lost"` or `"no_match"`. `OnConnectFailed(player)` fires on the host only: the player was matched but could not connect to it in 20 seconds (P2P setup only, not relay). |

Once the players are connected, their games stop calling GameFuse: messages and state go between the players only. A game calls GameFuse again when a connection drops (to get back), and when the host locks, kicks or ends.

A call that fails throws `GameFuseMultiplayerException`; its `Code` says why:

| `Code` | |
|---|---|
| `no_direct` | The game is set to P2P and this build cannot connect players directly: add the `com.unity.webrtc` package. |
| `not_host` | A host-only call (`SetState`, `UpdateState`, `Lock`, `Kick`, `End`) on a player who is not the host. Check `session.IsHost` first. |
| `plan_limit` | The game has used all of its plan's P2P matchmaking for the month. |
| `not_enabled`, `wrong_setup`, `country_not_allowed`, `not_found`, `full`, `busy`, `cancelled` | Multiplayer is off, the game is set to room code on servers, the player's country is not allowed, no session has that code, the session is full, GameFuse is taking too many calls, `LeaveQueue()` was called. |

When `End` cannot reach GameFuse or GameFuse refuses it, the task fails and the session stays open, so you can call it again.

Some networks block direct connections. Set the game to **relay** on the Multiplayer tab and the same code runs with every message passed on by the GameFuse multiplayer server; `session.Transport` is then `"relay"`, and every player's `Options` are in `session.Players` just as with direct connections. You can also pass your own STUN and TURN servers: `GameFuseP2PMultiplayerUnity.Create(iceServers: ...)`.

Works on desktop, mobile, the editor and WebGL. Events run on Unity's main thread. Full page: [P2P Multiplayer (Unity C#)](https://docs.gamefuse.co/C%23%20Unity%203D/p2p%20multiplayer/).

## Catch errors

```csharp
using GameFuse;

GameFuseErrors.CatchErrors();
```

Uncaught exceptions, `Debug.LogError` calls and desktop crashes then show up on your game's **Errors** tab. To send one yourself: `GameFuseErrors.SendError(exception)` or `GameFuseErrors.SendError("message")`. See [Catch Errors in Unity C#](https://docs.gamefuse.co/Errors/unity%20c%23/).

## Game files

Game files are big files your game downloads while it runs (map backgrounds, music, models), kept outside the build. You upload them in the **Files** tab of your game on the GameFuse dashboard or with `gamefuse files upload`; a game can only download them. They are not public: each game has a **file key**, and the SDK gets it for you with your Game ID and API key.

`GameFuseFiles.Download` gives the file back in memory:

```csharp
using GameFuse;
using UnityEngine;

async void LoadBackground(string mapName)
{
    GameFuseFile file = await GameFuseFiles.Download("maps/" + mapName + ".png");

    var texture = new Texture2D(2, 2);
    texture.LoadImage(file.Bytes);   // PNG or JPG bytes become a texture
    background.texture = texture;
}
```

Pass `saveToDevice: true` to also keep a copy on the device (under `Application.persistentDataPath/GameFuseFiles`). The next call only asks GameFuse whether the file changed: if not, the copy is used and nothing is downloaded. The copy is also used when the player is offline.

```csharp
GameFuseFile music = await GameFuseFiles.Download("music/theme.ogg", saveToDevice: true);

Debug.Log(music.LocalPath);    // where the copy is on the device
Debug.Log(music.FromDevice);   // true when the copy was used and nothing was downloaded
byte[] bytes = music.Bytes;    // still there; read from the copy when you ask for it

GameFuseFiles.IsOnDevice("music/theme.ogg");        // true
GameFuseFiles.DeleteFromDevice("music/theme.ogg");  // remove one copy
GameFuseFiles.ClearDevice();                        // remove every copy of this game's files
```

Unity loaders that take an address (textures, asset bundles, audio clips, `VideoPlayer.url`) can use `GameFuseFiles.GetUrl`, which gives the file's address with the file key in it:

```csharp
using UnityEngine.Networking;

string url = await GameFuseFiles.GetUrl("bundles/level1.bundle");
using (var request = UnityWebRequestAssetBundle.GetAssetBundle(url))
{
    await request.SendWebRequest();
    AssetBundle bundle = DownloadHandlerAssetBundle.GetContent(request);
}
```

When something is wrong, `Download` throws a `GameFuseApiException` that says what in plain words: no file with that name (`GameFuseNotFoundException`), the file was taken offline, a download limit was reached (with how long to wait), or the Game ID and API key are missing or wrong. File names use `/` between folders; names with `..`, a backslash or a leading slash are refused. See [Loading Files in Your Game](https://docs.gamefuse.co/Game%20Files/loading%20files%20in%20your%20game/).

## Sample

In the Package Manager, select **GameFuse SDK** and import **GameFuse Sample UI**. It has sign in, store, friends, groups, messages, leaderboards and game rounds panels.

## Coming from 1.x

Version 2.0 replaced the old callback API (`GameFuse.SetUpGame`, `GameFuse.SignIn(..., callback)`, namespace `GameFuseCSharp`) with the async API above. The old code is kept on the [`legacy-callback-api`](https://github.com/GameFuseCo/game-fuse-cs/tree/legacy-callback-api) branch. The changes are listed in the [changelog](com.gamefuse.sdk/CHANGELOG.md).

## Tests

The multiplayer, error and game files code, the models and the rules for sending a request again are tested outside Unity, and the whole `Runtime` folder is compile-checked against stand-ins of the Unity API:

```sh
cd com.gamefuse.sdk/Tests~/GameFuse.Multiplayer.Tests && dotnet test
cd ../GameFuse.Unity.CompileCheck && dotnet build && dotnet build -p:WebGL=true
```

P2P Multiplayer is tested inside Unity, in batch mode, against the local test stack of the `game-fuse-rails` repository (`multiplayer/scripts/test-stack.mjs`): players in one editor connected with real WebRTC, the same tests through the relay, and a Unity player with a JavaScript player. The Unity project needs this package, `com.unity.webrtc` and `com.unity.test-framework` in its `Packages/manifest.json`:

```sh
com.gamefuse.sdk/Tests~/run-p2p-unity-tests.sh <unity project folder>
```

A WebGL build of `Tests~/GameFuse.P2P.WebGLTest` plays a session of three players with each setup in headless Chrome: `node com.gamefuse.sdk/Tests~/run-p2p-webgl-test.mjs <WebGL build folder>` (the file says how to make the build).

## License

MIT. Use it, change it, ship it, sell games with it; no permission needed. See [LICENSE](LICENSE). It comes as-is: GameFuse keeps it working with current engine versions as best it can, but a copy you download may fall behind newer engines or service changes over time.
