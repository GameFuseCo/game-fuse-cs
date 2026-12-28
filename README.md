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
| `OnPlayers`, `OnHost`, `OnMessage`, `OnState`, `OnRound`, `OnReconnecting`, `OnReconnected`, `OnClosed` | Events. Each returns an `Action` that removes the listener. `OnClosed` gives `"ended"`, `"kicked"`, `"left"`, `"lost"` or `"no_match"`. |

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
