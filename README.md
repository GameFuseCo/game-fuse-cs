# GameFuse SDK for Unity (C#)

Use GameFuse in your Unity game: sign up and sign in, player data, store, credits, friends, groups, chat, leaderboards, game rounds, realtime multiplayer and error reports. One package, one namespace (`GameFuse`), no prefab or component to place in a scene.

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

The signed-in player is also in `GameFuseUser.CurrentUser`. Every call is `async` and throws on failure (`GameFuseApiException` when GameFuse refuses the request).

Store, friends, groups, chat and game rounds are methods on `GameFuseUser` too. See the [class methods page](https://docs.gamefuse.co/C%23%20Unity%203D/class%20methods/).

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

## Catch errors

```csharp
using GameFuse;

GameFuseErrors.CatchErrors();
```

Uncaught exceptions, `Debug.LogError` calls and desktop crashes then show up on your game's **Errors** tab. To send one yourself: `GameFuseErrors.SendError(exception)` or `GameFuseErrors.SendError("message")`. See [Catch Errors in Unity C#](https://docs.gamefuse.co/Errors/unity%20c%23/).

## Sample

In the Package Manager, select **GameFuse SDK** and import **GameFuse Sample UI**. It has sign in, store, friends, groups, messages, leaderboards and game rounds panels.

## Coming from 1.x

Version 2.0 replaced the old callback API (`GameFuse.SetUpGame`, `GameFuse.SignIn(..., callback)`, namespace `GameFuseCSharp`) with the async API above. The old code is kept on the [`legacy-callback-api`](https://github.com/GameFuseCo/game-fuse-cs/tree/legacy-callback-api) branch. The changes are listed in the [changelog](com.gamefuse.sdk/CHANGELOG.md).

## Tests

The multiplayer and error code is tested outside Unity, and the whole `Runtime` folder is compile-checked against stand-ins of the Unity API:

```sh
cd com.gamefuse.sdk/Tests~/GameFuse.Multiplayer.Tests && dotnet test
cd ../GameFuse.Unity.CompileCheck && dotnet build && dotnet build -p:WebGL=true
```

## License

MIT. Use it, change it, ship it, sell games with it; no permission needed. See [LICENSE](LICENSE). It comes as-is: GameFuse keeps it working with current engine versions as best it can, but a copy you download may fall behind newer engines or service changes over time.
