# GameFuse SDK for Unity

Sign up and sign in, player data, store, credits, friends, groups, chat, leaderboards, game rounds, realtime multiplayer and error reports for your Unity game. You need a free account and a game on https://gamefuse.co.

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
- Error reports: `GameFuseErrors.CatchErrors()`, https://docs.gamefuse.co/Errors/unity%20c%23/
- Game files (big files downloaded while the game runs): `GameFuseFiles.Download(path, saveToDevice)`, `GameFuseFiles.GetUrl(path)`, https://docs.gamefuse.co/Game%20Files/loading%20files%20in%20your%20game/

## Sample UI

1. In the Package Manager, select the GameFuse SDK package.
2. Press **Import** next to "GameFuse Sample UI" in the Samples section.
3. Open the sample scene in your project's Assets folder.

## Support

https://gamefuse.co
