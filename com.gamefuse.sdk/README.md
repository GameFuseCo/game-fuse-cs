# GameFuse SDK for Unity

Sign up and sign in, player data, store, credits, friends, groups, chat, leaderboards, game rounds, realtime multiplayer, P2P Multiplayer and error reports for your Unity game. You need a free account and a game on https://gamefuse.co.

## Getting started

1. Make a settings file: **Assets > Create > GameFuse > Settings**, name it `GameFuseSettings`, put it in a folder named `Resources`, and enter your Game ID and Game API Key. Or call `GameFuseSettings.Configure(gameId, gameApiKey)` once at start.
2. Call the SDK from any script:

```csharp
using GameFuse;

var user = await GameFuseUser.SignInAsync("player@example.com", "password123");
```

Everything is in the `GameFuse` namespace. Nothing has to be added to a scene.

Full docs: https://docs.gamefuse.co/C%23%20Unity%203D/getting%20started/

- Realtime multiplayer: `GameFuseMultiplayerUnity.Create()`, https://docs.gamefuse.co/Multiplayer/unity%20c%23%20client/
- P2P Multiplayer (GameFuse matches the players and makes the game round; the players send game data straight to each other; one player's game is the host; no room code and no multiplayer server to pay for): `GameFuseP2PMultiplayerUnity.Create()`, then `JoinQueue`, `CreateRoom` or `JoinRoom`. Add the `com.unity.webrtc` package (Package Manager > + > Add package by name) unless the game is a WebGL build or is set to relay. Once the players are connected, their games stop calling GameFuse. A call that fails throws `GameFuseMultiplayerException` with a `Code`: `no_direct` (the package is missing), `not_host` (a host-only call on a player who is not the host), `plan_limit` (the game's plan has no P2P matchmaking left this month). With relay, every player's `Options` are in `session.Players` too. https://docs.gamefuse.co/C%23%20Unity%203D/p2p%20multiplayer/
- Error reports: `GameFuseErrors.CatchErrors()`, https://docs.gamefuse.co/Errors/unity%20c%23/
- Game files (big files downloaded while the game runs): `GameFuseFiles.Download(path, saveToDevice)`, `GameFuseFiles.GetUrl(path)`, https://docs.gamefuse.co/Game%20Files/loading%20files%20in%20your%20game/

## Sample UI

1. In the Package Manager, select the GameFuse SDK package.
2. Press **Import** next to "GameFuse Sample UI" in the Samples section.
3. Open the sample scene in your project's Assets folder.

## Support

https://gamefuse.co
