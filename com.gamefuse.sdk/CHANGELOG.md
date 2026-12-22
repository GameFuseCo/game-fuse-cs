# Changelog

All notable changes to the GameFuse SDK will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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