# Changelog

All notable changes to the GameFuse SDK will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.4.1] - 2026-12-28

### Added
- P2P Multiplayer: `session.OnConnectFailed(player => ...)`. It tells the host's game that a player was matched but could not connect to it (a strict network or a VPN can block direct connections). It fires on the host only, once for a player who has been in the session and present for 20 seconds without their connection to the host opening, and again for the same player only if they connected later and then cannot once more. It does not fire for a player who connects within 20 seconds, for the host, on clients, or when the game is set to relay. The player stays in `session.Players` with `Connected` false: the host can wait, or `Kick` them. The JavaScript SDK has the same event, `connect_failed`.
- Doc comments on `GameFuseP2PMultiplayer.Token` and `IsGuest`. `Token` is the player's authentication token, for a guest too: send it as the `authentication-token` header to call GameFuse's REST routes as that player, for example to read a leaderboard as a guest.

## [2.4.0] - 2026-12-28

### Added
- P2P Multiplayer: `GameFuseP2PMultiplayer` and `GameFuseP2PSession`. GameFuse matches the players and makes the game round; the players then send game data straight to each other. One player's game is the host and holds the shared state. No room code is uploaded and there is no multiplayer server to pay for. Make the client with `GameFuseP2PMultiplayerUnity.Create()`, then `JoinQueue`, `CreateRoom` or `JoinRoom`.
  - Messages: `Send` (to the host), `SendTo` (one player), `Broadcast` (everyone else). Shared state, changed by the host only: `SetState`, `UpdateState`. Host only: `Lock`, `Kick`, `End` (saves each player's score and place to their game round).
  - Events: `OnPlayers`, `OnHost`, `OnMessage`, `OnState`, `OnRound`, `OnReconnecting`, `OnReconnected`, `OnClosed`.
  - When the host leaves or is lost, another player becomes the host and keeps the state.
  - Players connect with WebRTC when the game's Multiplayer tab is set to P2P. For that, add Unity's `com.unity.webrtc` package (Package Manager > + > Add package by name). The SDK works without it; joining a P2P game then says to add it. WebGL builds use the browser's own connections and do not need the package.
  - When the Multiplayer tab is set to relay, the same code runs with every message passed on by the GameFuse multiplayer server. Nothing more to install. Every player's `Options` are in `session.Players` with relay too (`GameFuseRoomPlayer` has `Options` as well).
  - Once the players are connected, their games stop calling GameFuse: a client calls it only while it has no connection to the host, and the host only while the session still takes players or a player is not connected. A game round made later reaches the connected players from the host.
  - A client that missed a state change asks the host for the whole state. A message longer than 64 KB is dropped by whoever gets it.
  - Errors are `GameFuseMultiplayerException` with a `Code`: `no_direct` (a P2P game in a build without `com.unity.webrtc`), `not_host` (a host-only call on a player who is not the host), `plan_limit` (the game's plan has no P2P matchmaking left this month), and GameFuse's other reasons (`not_enabled`, `wrong_setup`, `country_not_allowed`, `not_found`, `full`, `busy`).
  - When `End` fails, its task fails and the session stays open. `Kick` tells the player first, then GameFuse.
  - When the application quits, each session leaves and closes its connections, so the other players get a new host at once. A client you made yourself can call `GameFuseP2PMultiplayer.Quit()`.
  - The `com.unity.webrtc` package is used from version 3.0.0.
- Tests of P2P Multiplayer inside Unity (`Tests~/GameFuse.P2P.UnityTests`, run with `Tests~/run-p2p-unity-tests.sh`), with a JavaScript player (`Tests~/p2p-interop-node-player.mjs`), and in a WebGL build (`Tests~/GameFuse.P2P.WebGLTest`, `Tests~/run-p2p-webgl-test.mjs`).
- Sign in with Steam: `GameFuseUser.SignInWithSteamAsync(ticket)` signs the player in with a Steam session ticket and creates the player on the first sign-in. The game gets the ticket from Steamworks with `GetAuthTicketForWebApi("gamefuse")`; the package does not depend on Steamworks.NET or Facepunch.Steamworks. Ask Steam for a new ticket for each sign-in and send it straight away. The game's Steam App ID and Steamworks publisher Web API key must first be saved in the **Steam Integration** tab of the game page in the GameFuse dashboard. The answer is the player's full data, the same as `SignInAsync` gives; `Email` is empty for a player made by Steam sign-in. A Steam sign-in does not replace the player's token.
- `user.LinkSteamAsync(ticket)` links a Steam account to a signed-in player, for games that had email players before they added Steam: sign in by email one time, then link. It fills the user's Steam fields. Status 409 with `ApiErrorCode` `steam_already_linked` or `player_already_linked` when the link cannot be made.
- `GameFuseSteam.TicketToHex(bytes, length)` turns the ticket bytes Steamworks gives into the lowercase hex text `SignInWithSteamAsync` and `LinkSteamAsync` take.
- `GetSteamFriendsAsync(force)` gives the player's Steam friends who also play the game (`SteamFriends`, 200 at most), says why there is no list (`SteamFriendsUnavailable`: `"not_steam_player"` or `"steam_not_set_up"`) and whether their Steam friends list is private (`SteamFriendsPrivate`). The answer is kept for 60 seconds and calls made at the same time share one request; `force: true` asks GameFuse anyway. The kept answer is dropped on sign-out, on a new sign-in and after `LinkSteamAsync`.
- `SteamId`, `SteamName`, `SteamAvatarUrl` and `IsSteamUser` on `GameFuseUser`, `User`, `Friend`, `FriendRequest` and `UserRankInfo`. `SteamId` is only filled for the signed-in player and for the players in `SteamFriends`; other players have `SteamName` and `SteamAvatarUrl`. All are null for a player with no Steam account.
- `GameFuseApiException.ApiErrorCode` is filled from the `code` of an error answer for every kind of exception, also `GameFuseNotAuthenticatedException` (401), `GameFuseForbiddenException` (403) and `GameFuseNotFoundException` (404). The Steam codes are constants in `GameFuseSteam.ErrorCodes`.
- `GameFuseApiException.RetryAfterSeconds`: the seconds GameFuse asks to wait (the `Retry-After` header of a 503 answer of the Steam calls), or null.
- `ApiRequestOptions.NoRetry` and `ITransportWithOptions.SendAsync` send one request without sending it again. `GetSteamFriendsAsync` and `LinkSteamAsync` use it: after a 503 answer they are not sent again.

### Changed
- `UnityWebRequestTransport` is built on the new `ApiTransport`, which holds the part that does not need Unity (HTTP method, JSON body, headers, when a request is sent again). Calls behave as before.

### Fixed
- Multiplayer in WebGL builds: the SDK looked for the browser client (`gameFuseMultiplayer.js`) as `window.GameFuseMultiplayer`, but a class from a `<script>` tag is not a property of `window`, so the client was not found in the browser. It is now looked up by its name.

## [2.3.1] - 2026-12-22

### Fixed
- Multiplayer on gamefuse.co: `SignInAsGuest` and joining a room failed with "GameFuse refused to give a join ticket (403)" in a built game, because the request carried no User-Agent. The multiplayer client now sends one.
- Multiplayer on gamefuse.co: when room code ends a room, kicks a player or no match is found, `OnClosed` now gives the real reason (`ended`, `kicked`, `error`, `no_match`). Before, it gave `lost` after trying to get back in, because the reason was only read from the close code and that code does not reach the game on gamefuse.co.
- Multiplayer: when GameFuse refuses a guest, a join ticket or a join with a plain-text reason, that reason is the exception's message. Before, the message was only "GameFuse refused to give a join ticket (403)".
- `GetUserDetailsAsync()` now keeps what the server sent: `Credits`, `Score`, `Groups`, friends and the other fields of the signed-in user are up to date after it. Before, it asked the server and threw the answer away, so credits added by room code or the dashboard never showed.

## [2.3.0] - 2026-12-22

### Added
- `GameFuseGame.GetAsync()` gives the game's ID, name, description and game variables, and `GameFuseGame.GetVariablesAsync()` gives the game variables by key. Both use the Game ID and API key from `GameFuseSettings` and work before anyone signs in.
- `GetLeaderboardEntriesAsync(leaderboardName, limit, onePerUser)` reads a leaderboard without asking for the game's ID again, with the choice of one entry per player.
- `GetCurrentUserGameRoundsAsync(gameType, ...)` and `GetGameRoundsForUserAsync(userId, gameType, ...)` give only the rounds of one game type.
- `LeaderboardEntryModel.MetadataDictionary` gives a leaderboard entry's extra data as a dictionary, whichever way it was saved: as an object, as JSON text (this package), or as JSON text wrapped as text again (older entries saved by the JavaScript library).
- Groups: `JoinGroupAsync` and `LeaveGroupAsync`, and `InviteUserToGroupAsync` (by user ID or username), `AcceptGroupInviteAsync`, `DeclineGroupInviteAsync`, `CancelGroupConnectionAsync`, `RemoveGroupMemberAsync`, `MakeGroupAdminAsync`, `UpdateGroupAsync`, `DeleteGroupAsync` and `SearchGroupsAsync`. `MyGroupInvite` now has the invite's `Id` and `Status`.
- `GameFuseApiException.ResponseBody` holds the answer GameFuse sent, as it came.
- Tests of reading answers, error texts and when a request is sent again, outside Unity (`Tests~/GameFuse.Multiplayer.Tests/ApiTests.cs`).

### Fixed
- A game round saved with no place could not be read: `CreateGameRoundAsync` with no `place` threw, and one such round made `GetCurrentUserGameRoundsAsync` throw for that player. `Place` is now 0 for a round with no place. The same goes for any other number or yes/no value GameFuse sends as empty.
- A call whose answer could not be read was sent again up to three more times, so one `CreateGameRoundAsync` could save four rounds. A request is no longer sent again once GameFuse has answered it. Calls that change something (POST, PUT, PATCH, DELETE) are sent again only when the request never reached GameFuse; calls that read (GET) are still sent again after a 5xx answer or no answer.
- A failed call said only `Request failed with status: UnprocessableEntity`. The exception's message is now the text GameFuse sent, for example `The user with duneunreal does not exist for this game` or `Invalid email or password`.
- `Chat.GroupId` was always empty. It is now the group's ID for a group's chat.
- Game round extra data saved as text (by another library) no longer stops the round from being read.

### Changed
- Every group call says in one line what it is for. The second set of group calls in `GameFuseUser.Groups.cs` was commented-out code that asked for addresses GameFuse does not have; it is replaced by the working calls listed above.
- The package no longer writes the player's sign-in token to the Unity log on every request.

## [2.2.2] - 2026-12-22

### Fixed
- iOS and tvOS: copies kept with `saveToDevice: true` were included in the player's iCloud backup. Each saved copy is now marked to stay out of the backup, as Apple asks for files an app can download again.

## [2.2.1] - 2026-12-22

### Fixed
- WebGL builds: copies kept with `saveToDevice: true` were gone after the page was reloaded unless the page set `config.autoSyncPersistentDataPath`. The package now writes them to the browser's IndexedDB itself after each download, `DeleteFromDevice` and `ClearDevice`.

## [2.2.0] - 2026-12-22

### Added
- Game files: `GameFuseFiles.Download(path, saveToDevice)` downloads a file you uploaded on the Files tab of your game. It comes back in memory (`Bytes`); with `saveToDevice: true` a copy is also kept under `Application.persistentDataPath/GameFuseFiles` (`LocalPath`), downloaded again only when the file changed, and used when GameFuse cannot be reached (`FromDevice`).
- `GameFuseFiles.IsOnDevice(path)`, `DeleteFromDevice(path)` and `ClearDevice()` for the copies on the device, and `GameFuseFiles.GetUrl(path)` for Unity loaders that take an address (textures, asset bundles, audio, video).
- The game's file key is fetched for you with the Game ID and API key, and fetched again once when GameFuse refuses it (after you make a new key).
- Tests of the game files code outside Unity (`Tests~/GameFuse.Multiplayer.Tests/FilesTests.cs`).

### Fixed
- Error reports said SDK version 2.0.0; they now say the package's version.

## [2.1.0] - 2026-12-01

### Changed
- Needs Unity 6.3 LTS (6000.3) or newer. Compiled with no errors and no deprecated calls against Unity 6000.3.29f1 and 6000.6.11f1 (editor, desktop player and WebGL).

### Added
- MIT license (`LICENSE.md`).

### Fixed
- WebGL: a request that got a 5xx answer hung forever, because Task.Delay never finishes in WebGL. Retries now wait with Unity's Awaitable.

## [2.0.0] - 2026-12-01

One package now has everything. The async API (this file's 1.0.0) and the package that had realtime
multiplayer and the error catcher (1.1.0, the old callback API) are joined.

### Added
- Realtime multiplayer: `GameFuseMultiplayerUnity.Create()`, `GameFuseMultiplayer`, `GameFuseRoom` (desktop, mobile, editor and WebGL)
- Error reports: `GameFuseErrors.CatchErrors()` and `GameFuseErrors.SendError(...)`
- `GameFuseSettings.Configure(gameId, gameApiKey)` sets the game ID and API key from code, so a settings asset is optional
- `GameFuseUser.AuthenticationToken` is public (for `GameFuseMultiplayer.UseToken`)
- A compile check of the whole Runtime folder outside Unity (`Tests~/GameFuse.Unity.CompileCheck`)

### Changed
- Multiplayer and error classes moved from the `GameFuseCSharp` namespace to `GameFuse`
- Multiplayer and the error catcher read the game ID and API key from `GameFuseSettings`; `GameFuse.SetUpGame` is gone
- `GameFuse.CatchErrors()` / `GameFuse.SendError()` are now `GameFuseErrors.CatchErrors()` / `GameFuseErrors.SendError()`

### Removed
- The callback API (`GameFuse.SetUpGame`, `GameFuse.SignIn`, `GameFuseUser.AddCredits(..., callback)` and the rest) and its
  `GameFuseInitializer` prefab. It is kept on the `legacy-callback-api` branch.

## [1.0.0] - 2025-05-17

### Added
- Initial release of the GameFuse SDK
- Authentication (sign up, sign in, sign out)
- User profile management
- Game rounds API integration
- Store integration
- Credits system
- Friends system
- Groups functionality
- Messaging capabilities
- Leaderboards
- Editor API testing tool
- Sample UI implementation