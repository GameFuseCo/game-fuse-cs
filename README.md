# Game Fuse C#
Use Game Fuse C# in your Unity project to easily add authenticaion, user data, leaderboards, in game stores and more all without writing and hosting any servers, or writing any API code. Its never been easier to store your data online! Game Fuse is always free for hobby and small indie projects. With larger usage there are metered usage fees.

## What's new

- **Realtime multiplayer for Unity:** `GameFuseMultiplayer` covers matchmaking queues, private rooms with a 6-character code, messages both ways and reconnecting after a drop. It uses only .NET's built-in `ClientWebSocket` and `HttpClient`, with no extra packages, and works in WebGL builds too (there it uses the browser's own WebSocket). See [Multiplayer](#multiplayer) below and the [Unity C# client docs](https://docs.gamefuse.co/Multiplayer/unity%20c%23%20client/).
- **Catch errors:** `GameFuse.CatchErrors()` sends your game's exceptions, logged errors and crashes to the Errors tab on the dashboard; `GameFuse.SendError(...)` sends your own. See [Catch errors](#catch-errors).
- **AI coding tools (MCP):** connect Claude Code, Cursor and others to your GameFuse games. See [AI coding tools (MCP)](#ai-coding-tools-mcp).
- **Docs:** everything is at https://docs.gamefuse.co.

## Getting Started
The first step of integrating GameFuse with your project, is to make an account at https://www.gamefuse.co.
After creating your account, add your first game and note the ID and API Token.
With this setup, you can now connect via your game client. Download and unzip the code from https://github.com/GameFuseCo/game-fuse-cs
then add to your Unity project in the Scripts folder.
If you would like to see an example of how the code works, check out https://github.com/game-fuse/game-fuse-unity-example

At this point in time, you would add the prefab in this folder GameFuseInitializer
You can also build this manually by adding new GameObject to your first scene, and add a number of script componenets:
- GameFuse.cs
- GameFuseLeaderboardEntry.cs
- GameFuseUser.cs
- GameFuseUtilities.cs
- GameFuseStoreItem.cs

At this point in time you have the library installed in your game, and you are ready to connect


## Connecting to Game Fuse

The first step in using GameFuse after it is installed and your account is regestered is to run the SetUpGame function. After this step you can run other functions to register users, sign in users, read and write game data.

In any script on your first scene you can run:

```

void Start () {
    var gameID = 'Your Game ID Here';
    var gameToken 'your Game Token Here';

    # 3rd param is the function below, GameFuse will call this function when it is done connecting your game
    GameFuse.SetUpGame(gameID, gameToken, GameSetUpCallback);
}



void GameSetUpCallback(string message, bool hasError) {
    if (hasError)
    {
        Debug.Error("Error connecting game: "+message);
    }
    else
    {
        Debug.Log("Game Connected Successfully")
        foreach (GameFuseStoreItem storeItem in GameFuse.GetStoreItems())
        {
            Debug.Log(storeItem.GetName() + ": " + storeItem.GetCost());
        }
    }
}

```

After completion of this GameFuse function, for this code example, we print out names and costs of all the store items in your virtual store. This prooves the initial sync worked. Note this will only print out store items if you added some on your GameFuse dashboard.

## Signing game users up

Enable users to sign up in your Unity game with the following code. They will be saved on your GameFuse Game and can then login from other devices since the data is saved online.
Add a method on a MonoBehavior on your sign up scene after you have collected your inputted username and password. Maybe this is on a a button function for a 'submit' or 'register' button.
Username is mandatory but it is just for display. Later sign in attempts will use email not username

```
#Feed in your users email, username and password here
void SignUp (email, password, password_confirmation, username) {
	#5th parameter is the callback when execution is complete
  	GameFuse.SignUp(userEmail, "password", "password", username, SignedUp);
}

void SignedUp(string message, bool hasError) {
  	if (hasError)
  	{
    	Debug.Error("Error signign up: "+message);
  	}
  	else
  	{
    	Debug.Log("Signed Up: " + GameFuseUser.CurrentUser.GetName());
  	}
}
```

## Signing game users in


Signing In Follows the same protocal as signing up, just with different parateters. As always, there is a callback function to let you know your sign in has been successful or not.
Email and password (not username), will be used to sign in

```
#Feed in your users email and password here
void SignIn (email, password, SignedIn) {
	#3rd parameter is the callback when execution is complete
  	GameFuse.SignIn(userEmail, password, SignedIn);
}

void SignedIn(string message, bool hasError) {
  	if (hasError)
  	{
      	Debug.Error("Error signign up: "+message);
  	}
  	else
  	{
      	Debug.Log("Logged In: " + GameFuseUser.CurrentUser.GetName());
      	Debug.Log("Current Credits: " + GameFuseUser.CurrentUser.GetCredits());
  	}
}
```

## Creating store items on the web


To create store items on the web, navigate to your GameFuse.co home page, and sign in if you are not already
You can click on your Game on the homepage you want to add items for. On this page if you scroll down to the Store Items section, you will see + STORE ITEM button, here you can add in Name, Cost, Description, and Category. All are mandatory but do not need to used in your game. The store feature does not integrate real payment systems, this is for items you want your users to be able to "unlock" with in-game-currency or with achievements in the game. How you configure that is up to you.

## Using the store in your game

Store Items Library are downloaded upon SignIn() and SignUp(), The Items will be refreshed every time the user signs in or signs up again.
To access store items and attributes by calling  the following code. This doesnt sync them with the available items on the server, it is simply showing you the results downloaded on sign in or sign up.

```
foreach (GameFuseStoreItem storeItem in GameFuse.GetStoreItems())
{
    Debug.Log(storeItem.GetName());  //FireBow
    Debug.Log(storeItem.GetCategory()); //BowAndArrows
    Debug.Log(storeItem.GetId()); //12
    Debug.Log(storeItem.GetDescription());  //A bow and arrow item that shoots fire arrows
    Debug.Log(storeItem.GetCost()); // 500 (credits)
}
```

To access purchased store items by your current logged in user call the following. Because these are downloaded on login, there is no callback for this! It is already available!
This will throw an error if you are not signed in already

```
List < GameFuseStoreItem > items = GameFuseUser.CurrentUser.GetPurchasedStoreItems();
```

To Purchase a store item simply call the code below.
Because this function talks to the server, it will require a callback. If the user doesnt have enough credits on their account (see next section), the purchase will fail
This function will refresh the GameFuseUser.CurrentUser.purchasedStoreItems List with the new item

```
void PurchaseItem(store_item){
  Debug.Log(GameFuseUser.CurrentUser.purchasedStoreItems.Count); // Prints 0
  GameFuseUser.PurchaseStoreItem(GameFuse.GetStoreItems().First, PurchasedItemCallback)
}

void PurchasedItemCallback(string message, bool hasError) {
  if (hasError)
  {
      Debug.Error("Error purchasing item: "+message);
  }
  else
  {
      Debug.Log("Purchased Item");
      Debug.Log(GameFuseUser.CurrentUser.purchasedStoreItems.Count); // Prints 1
  }
}
```


## Using Credits


Credits are a numeric attribute of each game user. It is a simple integer value.
You can add them manually and they are detracted automatically upon store item purchases
Below is a script to demonstrate the full lifecycle of credits on a signed in user. First it prints the credits your signed in user has, then prints the cost of the first store item, then it adds credits to your user. Because this syncs with the server, it requires a callback. Upon success, you will see the user now has more credits when logged. At this point in time you can then run the purchase store item function successfully.

```
void Start(){
    Debug.Log(GameFuseUser.CurrentUser.credits;  // Prints 0
    Debug.Log(GameFuse.GetStoreItems().First.cost) // Prints 25 (or whatever you set your first item to on the web dashboard)
    GameFuseUser.CurrentUser.AddCredits(50, AddCreditsCallback);
}

void AddCreditsCallback(string message, bool hasError)
{
    if (hasError)
    {
        Debug.Error("Error adding credits: " + message);
    }
    else
    {
      Debug.Log(GameFuseUser.CurrentUser.credits;  // Prints 50
      GameFuseUser.PurchaseStoreItem(GameFuse.GetStoreItems().First, PurchasedItemCallback)

    }

}

void PurchasedItemCallback(string message, bool hasError) {
  if (hasError)
  {
      Debug.Error("Error purchasing item: "+message);
  }
  else
  {
      Debug.Log("Purchased Item");
      Debug.Log("Current Credits: " + GameFuseUser.CurrentUser.GetCredits());
  }
}

```
## Custom user data


Custom user data or Key Value pairs are a simple way to save any kind of data for a particular user.
Some examples might be {"world_2_unlocked":"true"}, {"player_color","red"}, {"favorite_food","Onion"}
These are downloaded to your system upon login, and synced when one is updated. You can access with GameFuseUser.CurrentUser.attributes

All values and keys must be strings. If you want to use other data structures like arrays, you could stringify the array on save, and convert the saved string to an array on load.

```
void Start(){
    Debug.Log(GameFuseUser.CurrentUser.attributes.Count);  // Prints 0
    Debug.Log(GameFuseUser.CurrentUser.GetAttributeValue("CURRENT_LEVEL") == null); // Prints true
    GameFuseUser.CurrentUser.SetAttribute("CURRENT_LEVEL", "5", SetAttributeCallback);
}

void SetAttributeCallback(string message, bool hasError) {
  if (hasError)
  {
      Debug.Error("Error setting attribute: "+message);
  }
  else
  {
      Debug.Log(GameFuseUser.CurrentUser.GetAttributeValue("CURRENT_LEVEL")); // Prints "5"
  }
}
```

## In game leaderboard

Leaderboards can be easily created within GameFuse
From the Unity game client, a Leaderboard Entry can be added with a leaderboard_name, score, and extra_attributes (metadata) for the current signed in user
Leaderboards can be downloaded for a specific leaderboard_name, which would gather all the high scores in order for all users in the game or
Leaderboards can be downloaded for a specific user, so that you can download the current users leaderboard data for all leaderboard_names
The below example shows submitting 2 leaderboard entries, then retrieving them for the game, and for the current user


```
void Start(){
  var extraAttributes = new Dictionary < string, string > ();
  extraAttributes.Add("deaths", "15");
  extraAttributes.Add("Jewels", "12");
  GameFuseUser.CurrentUser.AddLeaderboardEntry("Game1Leaderboard",10, extraAttributes, LeaderboardEntryAdded);
}

void LeaderboardEntryAdded(string message, bool hasError)
{
    if (hasError)
    {
        print("Error adding leaderboard entry: " + message);
    }
    else
    {

        print("Set Leaderboard Entry 2");
        var extraAttributes = new Dictionary < string, string > ();
        extraAttributes.Add("deaths", "25");
        extraAttributes.Add("Jewels", "15");

        GameFuseUser.CurrentUser.AddLeaderboardEntry("Game1Leaderboard", 7, extraAttributes, LeaderboardEntryAdded2);

    }
}

void LeaderboardEntryAdded2(string message, bool hasError)
{
    if (hasError)
    {
        print("Error adding leaderboard entry 2: " + message);
    }
    else
    {
        print("Set Leaderboard Entry 2");
        GameFuseUser.CurrentUser.GetLeaderboard(5, true, LeaderboardEntriesRetrieved);
    }
}

void LeaderboardEntriesRetrieved(string message, bool hasError)
{
    if (hasError)
    {
        print("Error loading leaderboard entries: " + message);
    }
    else
    {

        print("Got leaderboard entries for specific user!");
        foreach( GameFuseLeaderboardEntry entry in GameFuse.Instance.leaderboardEntries)
        {
            print(entry.GetUsername() + ": " + entry.GetScore().ToString() + ": " + entry.GetLeaderboardName() );
            foreach (KeyValuePair < string,string > kvPair in entry.GetExtraAttributes())
            {
                print(kvPair.Key + ": " + kvPair.Value);
            }

        }
        GameFuse.Instance.GetLeaderboard(5, true, "Game1Leaderboard", LeaderboardEntriesRetrievedAll);

    }
}

void LeaderboardEntriesRetrievedAll(string message, bool hasError)
{
    if (hasError)
    {
        print("Error loading leaderboard entries: " + message);
    }
    else
    {
        print("Got leaderboard entries for whole game!");
        foreach (GameFuseLeaderboardEntry entry in GameFuse.Instance.leaderboardEntries)
        {
            print(entry.GetUsername() + ": " + entry.GetScore().ToString() + ": " + entry.GetLeaderboardName());
            foreach (KeyValuePair < string, string > kvPair in entry.GetExtraAttributes())
            {
                print(kvPair.Key + ": " + kvPair.Value);
            }

        }

    }
}
```

You can also clear all leaderboard entries for a particular leaderboard_name for the current user like this:

```
void Start(){
  var extraAttributes = new Dictionary < string, string > ();
  extraAttributes.Add("deaths", "15");
  extraAttributes.Add("Jewels", "12");
  GameFuseUser.CurrentUser.AddLeaderboardEntry("Game2Leaderboard",10, extraAttributes, LeaderboardEntryAdded);
}

void LeaderboardEntryAdded(string message, bool hasError)
{
    if (hasError)
    {
        print("Error adding leaderboard entry: " + message);
    }
    else
    {

        print("Clear Leaderboard Entry 2");
        GameFuseUser.CurrentUser.ClearLeaderboardEntries("Game2Leaderboard", LeaderboardEntryCleared);

    }
}

void LeaderboardEntryCleared(string message, bool hasError)
{
    if (hasError)
    {
        print("Error adding leaderboard entry: " + message);
    }
    else
    {
        print("User will no longer have leaderboard entries for 'Game2Leaderboard'");

    }
}
```


## Catch errors

Send your game's errors, exceptions and crashes to the **Errors** tab of your game on the GameFuse dashboard, which groups them, graphs them and emails you about new errors and bursts. One line at start, on the main thread:

```
GameFuse.SetUpGame(gameID, gameToken, GameSetUpCallback);
GameFuse.CatchErrors();   // or CatchErrors(release: "1.0.3", captureLoggedErrors: false)
```

It can go before `SetUpGame` finishes: events wait until the game id and token are known. `release` defaults to `Application.version`.

What it catches: uncaught exceptions (`level` "exception"), `Debug.LogError` and failed asserts (`level` "error"; turn off with `captureLoggedErrors: false`), `AppDomain.CurrentDomain.UnhandledException` and unobserved task exceptions. Each event gets the platform, SDK version, release, OS, device, the signed-in GameFuse player and the active scene.

Send one yourself (works without `CatchErrors`, still needs `SetUpGame`):

```
try { LoadSave(); }
catch (Exception e) { GameFuse.SendError(e, new Dictionary<string, object> { { "slot", 2 } }); }

GameFuse.SendError("Shop prices did not load");
```

How it behaves:
- Every event is saved first to `Application.persistentDataPath/GameFuse/pending-errors.json` (at most 50), then sent in batches of up to 25 about 2 seconds later, with `UnityWebRequest` (works in WebGL builds). Whatever was not sent is sent on the next start, marked as from the last session.
- Desktop builds (not the editor, mobile, WebGL or consoles) leave a "running" file while the game runs; if it is still there next start, a "crash" event "The game closed unexpectedly last time" is sent.
- At most 30 events a minute, and the same error at most 5 times a minute. It never throws and never reports its own failures.

Docs: https://docs.gamefuse.co/Errors/overview/


## Multiplayer

GameFuse Multiplayer runs your game's rooms on GameFuse's servers: players join a queue, open a private room with a 6-character code, or join one by code, and your room code (one JavaScript file you upload) runs the match. The C# client is in `Runtime/Multiplayer` and speaks the same protocol, with the same API shape, as the browser client.

Docs:
- Overview: https://docs.gamefuse.co/Multiplayer/overview/
- Quick start: https://docs.gamefuse.co/Multiplayer/quick%20start/
- Unity C# client reference: https://docs.gamefuse.co/Multiplayer/unity%20c%23%20client/
- Room code reference: https://docs.gamefuse.co/Multiplayer/room%20code%20reference/
- Connection drops and rejoining: https://docs.gamefuse.co/Multiplayer/connection%20drops%20and%20rejoining/

### Uploading your room code

Room code is uploaded with the `gamefuse` command line tool (Node.js):

```
npm i -g gamefuse
gamefuse multiplayer init --game-name pong --game-mode default --game <your game id>
# edit the room.js it made, put your upload key (from the dashboard) in .env, then:
gamefuse multiplayer deploy
```

`gamefuse multiplayer init` makes a `pong-default-gamefuse-multiplayer/` folder with a working example `room.js`; `gamefuse multiplayer deploy` checks and uploads it. Turn multiplayer on for the game on its Multiplayer tab in the dashboard.

### Using it in Unity

Set up GameFuse as usual, then make the multiplayer client with `GameFuseMultiplayerUnity.Create()`. It takes the game id and token from `GameFuse.SetUpGame`, keeps a guest's token in `PlayerPrefs` (so a guest stays the same player between runs), delivers events on the main thread, and plays as the signed-in `GameFuseUser` if there is one.

```csharp
using System.Collections.Generic;
using GameFuseCSharp;
using UnityEngine;

public class Match : MonoBehaviour
{
    GameFuseMultiplayer mp;
    GameFuseRoom room;

    void Start()
    {
        GameFuse.SetUpGame("Your Game ID", "Your Game Token", OnGameSetUp);
    }

    async void OnGameSetUp(string message, bool hasError)
    {
        if (hasError) { Debug.LogError(message); return; }

        mp = GameFuseMultiplayerUnity.Create();      // uses the signed-in GameFuseUser, if any
        if (!mp.IsSignedIn) await mp.SignInAsGuest(); // otherwise plays as a guest

        try
        {
            room = await mp.Resume()                  // back into a room after a restart, if there was one
                ?? await mp.JoinQueue("1v1", new Dictionary<string, object> { { "clientVersion", "1" } });
        }
        catch (GameFuseMultiplayerException e)
        {
            // e.Code: "no_match", "rejected", "cancelled", "busy", or null (e.Message says what happened)
            Debug.LogError(e.Message);
            return;
        }

        Debug.Log("In room " + room.Code + " as " + room.Me.Name + " in seat " + room.Me.Seat);

        room.OnMessage((type, data) =>
        {
            // data is null, bool, long, double, string, List<object> or Dictionary<string, object>
            if (type == "state")
            {
                var state = (Dictionary<string, object>)data;
                var x = System.Convert.ToDouble(state["x"]);
            }
        });
        room.OnPlayers(players => Debug.Log(players.Count + " players"));
        room.OnReconnecting(() => Debug.Log("Connection lost, getting back in..."));
        room.OnReconnected(() => Debug.Log("Back in"));
        room.OnClosed((reason, detail) => Debug.Log("Room closed: " + reason + " " + detail));
    }

    void Update()
    {
        if (room != null && !room.IsClosed && Input.GetKeyDown(KeyCode.Space))
            room.Send("move", new Dictionary<string, object> { { "x", 1 }, { "jump", true } });
    }

    void OnDestroy()
    {
        if (room != null) room.Leave();
    }
}
```

Private rooms:

```csharp
var room = await mp.CreateRoom();                     // or mp.CreateRoom("superpong", options) for a game mode
Debug.Log("Tell your friend the code: " + room.Code);
var friendsRoom = await mp.JoinRoom("K7M2QX");
```

The API:

| | |
|---|---|
| `await mp.SignInAsGuest()` | plays as a guest (made once, then reused from PlayerPrefs) |
| `mp.UseToken(token)` / `mp.UseGameFuseUser()` | plays as a signed-in GameFuse user |
| `await mp.JoinQueue(queue, options)` | waits in a queue room (the queue name is the game mode) |
| `mp.LeaveQueue()` | stops waiting: the `JoinQueue` throws with `Code == "cancelled"` |
| `await mp.CreateRoom(gameMode, options)` / `await mp.JoinRoom(code, options)` | private rooms |
| `await mp.Resume()` | the room the game was in before it restarted, or null |
| `room.Code`, `room.Me` (`Id`, `Name`, `Seat`), `room.Players` | |
| `room.Send(type, data)` | to your room code's `message(room, player, type, data)`; at most 4 KB and 60 a second |
| `room.Leave()` | leaving on purpose (the room code hears `playerLeft(..., 'quit')`) |

Events (each `On...` returns an `Action` that removes the listener):

| Event | Arguments | When |
|---|---|---|
| `OnMessage` | `(string type, object data)` | the room code sent something. Messages that arrive before you add a listener are kept and given to it. |
| `OnPlayers` | `(IReadOnlyList<GameFuseRoomPlayer> players)` | the player list changed (`Id`, `Name`, `Seat`, `Connected`); called at once with the latest list |
| `OnReconnecting` | `()` | your connection dropped; the client is retrying (after 0.5, 1, 2, 3, 4, 5... seconds, for as long as the room holds your seat) |
| `OnReconnected` | `()` | you are back in the same seat |
| `OnClosed` | `(string reason, string detail)` | `"ended"`, `"kicked"` (detail = the reason given), `"lost"` (could not get back in time), `"left"`, `"error"`, `"no_match"` (nobody else came in time) |

Threads: events are queued and run when `mp.DispatchEvents()` is called; the dispatcher that `GameFuseMultiplayerUnity.Create()` adds calls it every `Update`, so your listeners run on Unity's main thread. Outside Unity (a server, a tool, tests), make the client yourself and either call `DispatchEvents()` from your loop or set `DispatchImmediately = true` to get events at once on a background thread:

```csharp
var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions
{
    GameId = "12", GameToken = "...",
    DispatchImmediately = true,          // default false: call mp.DispatchEvents() yourself
    // AutoReconnect = false,            // get OnClosed("lost") at once when the connection drops
    // Storage = new MyStorage(),        // IGameFuseMultiplayerStorage; default keeps the guest in memory
});
```

The multiplayer core (`Runtime/Multiplayer/*.cs`) is plain C# with no UnityEngine dependency (`ClientWebSocket`, `HttpClient`, its own MessagePack and JSON code); only `Runtime/Multiplayer/Unity/` uses UnityEngine.

**WebGL:** works with the same code. WebGL builds have no threads, `ClientWebSocket` or `HttpClient`, so in a WebGL build `GameFuseMultiplayerUnity.Create()` hands the networking to GameFuse's browser client through `Runtime/Multiplayer/Unity/GameFuseMultiplayerWebGL.jslib`, which uses the browser's own WebSocket and fetch. You do not change anything: the same `SignInAsGuest`, `JoinQueue`, `Send` and events work, on the main thread. The browser client is loaded from jsDelivr (`cdn.jsdelivr.net/gh/GameFuseCo/game-fuse-js@<commit>/V3/gameFuseMultiplayer.js`) the first time it is needed; to serve it yourself, add that file to your WebGL template with a `<script>` tag and it is used instead. A WebGL player and a desktop player can be in the same room. In the editor (Play mode) the normal C# client is used.

### Running the multiplayer tests

The tests are in `com.gamefuse.sdk/Tests~` (Unity ignores folders ending in `~`). They compile the core files directly (no Unity), as `netstandard2.0` with C# 8 so anything Unity would reject fails the build, and run them against a local multiplayer server: the shared test stack in `game-fuse-rails/multiplayer` (a fake GameFuse API plus the real host). You need the .NET 8 SDK, Node.js, and a checkout of `game-fuse-rails` next to this repository with `npm install` done in its `multiplayer` folder (or set `GAMEFUSE_MULTIPLAYER_DIR` to that folder).

```
cd com.gamefuse.sdk/Tests~
dotnet test GameFuse.Multiplayer.Tests
```

The tests start the stack themselves on ports 3192 (API) and 2692 (host); set `GF_TEST_RAILS_PORT` / `GF_TEST_HOST_PORT` to change them.

`WebGLBridgeTests` also run the WebGL `.jslib` in Node (`Tests~/webgl-bridge-harness.mjs`) with the browser client from a `game-fuse-js` checkout next to this repository (or set `GAMEFUSE_JS_DIR`), so a "WebGL" player is matched with a normal C# player. They do not run a real Unity WebGL build.

The same project also tests the error catcher's plain C# part (`Runtime/Errors`: queue, limits, batching, answers); those need no server: `dotnet test GameFuse.Multiplayer.Tests --filter ErrorsTests`.

## AI coding tools (MCP)

GameFuse has an MCP server: connect an AI coding tool (Claude Code, Cursor, Windsurf, VS Code and others) and it can read the docs, change game settings, and upload and run multiplayer room code for you.
- MCP server: https://docs.gamefuse.co/Multiplayer/mcp%20server/
- For AI coding agents: https://docs.gamefuse.co/Multiplayer/for%20ai%20coding%20agents/

Make an MCP key in the GameFuse dashboard (Account settings), then with Claude Code:

```
claude mcp add --transport http gamefuse https://gamefuse.co/mcp --header "Authorization: Bearer gfmcp_..."
```


## Class Methods

Check each model below for a list of methods and attributes.

```
###GameFuseUser.cs
your current signed in user can be retrieved with:
GameFuseUser user = GameFuse.CurrentUser;

public bool IsSignedIn();
public int GetNumberOfLogins();
public DateTime GetLastLogin();
public string GetUsername();
public int GetScore();
public int GetCredits();

public void AddCredits(int credits, Action < string, bool > callback = null);
public void SetCredits(int credits, Action < string, bool > callback = null);
public void AddScore(int credits, Action < string, bool > callback = null);
public void SetScore(int score, Action < string, bool > callback = null);
public Dictionary < string,string >  GetAttributes();
public Dictionary < string,string > .KeyCollection GetAttributesKeys();
public string GetAttributeValue(string key);
public void SetAttribute(string key, string value, Action < string, bool > callback = null);
public void RemoveAttribute(string key, Action < string, bool > callback = null);
public List < GameFuseStoreItem > GetPurchasedStoreItems();
public void PurchaseStoreItem(GameFuseStoreItem storeItem, Action < string, bool > callback = null);
public void PurchaseStoreItem(int storeItemId, Action < string, bool > callback = null);
public void RemoveStoreItem(int storeItemID, bool reimburseUser, Action < string, bool > callback = null);
public void RemoveStoreItem(GameFuseStoreItem storeItem, bool reimburseUser, Action < string, bool > callback = null);
public void AddLeaderboardEntry(string leaderboardName, int score, Dictionary extraAttributes = null, Action < string, bool > callback = null);
public void AddLeaderboardEntry(string leaderboardName, int score, Action < string, bool > callback = null);
public void GetLeaderboard(int limit, bool onePerUser, Action < string, bool > callback = null); //Get all leaderboard entries for current signed in user


###GameFuse.cs
public static void SetUpGame(string gameId, string token, Action < string, bool > callback = null);
public static void CatchErrors(string release = null, bool captureLoggedErrors = true); //Send errors, exceptions and crashes to the Errors tab
public static void SendError(Exception exception, Dictionary<string, object> context = null);
public static void SendError(string message, Dictionary<string, object> context = null);
public static string GetGameId();
public static string GetGameName();
public static string GetGameDescription();
public static List < GameFuseStoreItem > GetStoreItems() //Gets all store items (your library)
public static void SignIn(string email, string password, Action < string, bool > callback = null);
public static void SignUp(string email, string password, string password_confirmation, string username, Action < string, bool > callback = null);
public void GetLeaderboard(int limit, bool onePerUser, string LeaderboardName, Action < string, bool > callback = null); //Retrieves leaderboard for one specific Leaderboard Name


###GameFuseStoreItem.cs
public string GetName();
public string GetCategory();
public string GetDescription();
public int GetCost();
public int GetId();

###GameFuseLeaderboardEntry.cs
public string GetUsername();
public int GetScore();
public string GetLeaderboardName();
public Dictionary GetExtraAttributes();
```