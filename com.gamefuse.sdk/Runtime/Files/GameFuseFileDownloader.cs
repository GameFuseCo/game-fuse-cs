using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using GameFuse.Exceptions;

namespace GameFuse
{
    /// <summary>The part of GameFuseFiles that needs no Unity: builds the addresses, gets the game's
    /// file key, downloads, and keeps copies on the device. Tested outside Unity
    /// (Tests~/GameFuse.Multiplayer.Tests/FilesTests.cs).</summary>
    internal class GameFuseFileDownloader
    {
        public const string KeyHeader = "gamefuse-file-key";
        private const int KeyTimeoutSeconds = 30;

        private readonly IGameFuseFileHttp http;
        private readonly string apiBaseUrl;
        private readonly string gameId;
        private readonly string gameApiKey;
        private readonly GameFuseFileStore store;
        private Task<FilesAccess> access;

        /// <summary>Seconds one file download may take; 0 means no limit.</summary>
        public int DownloadTimeoutSeconds;

        private class FilesAccess
        {
            public string Url;
            public string Key;
        }

        /// <param name="deviceRoot">Folder that holds one folder per game (Unity:
        /// persistentDataPath/GameFuseFiles). Null when nothing can be stored.</param>
        public GameFuseFileDownloader(IGameFuseFileHttp http, string apiBaseUrl, string gameId, string gameApiKey, string deviceRoot)
        {
            this.http = http;
            this.apiBaseUrl = (string.IsNullOrEmpty(apiBaseUrl) ? "https://gamefuse.co/api/v3" : apiBaseUrl).TrimEnd('/');
            this.gameId = gameId == null ? "" : gameId.Trim();
            this.gameApiKey = gameApiKey == null ? "" : gameApiKey.Trim();
            var idIsAFolderName = this.gameId.Length > 0 && this.gameId.IndexOfAny(new[] { '/', '\\', ':', '.' }) < 0;
            store = new GameFuseFileStore(idIsAFolderName ? deviceRoot : null, this.gameId);
        }

        #region paths
        /// <summary>Throws when the name is not a plain "folder/file" name. Names that could point
        /// outside the game's folder ("..", a backslash, a leading slash, an empty part) are refused
        /// before any request or disk access.</summary>
        public static void CheckPath(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("Give the name of a game file, such as \"maps/forest.png\".", "path");
            if (path.IndexOf('\\') >= 0) throw new ArgumentException("The game file name '" + path + "' has a backslash. Use / between folders.", "path");
            if (path[0] == '/') throw new ArgumentException("The game file name '" + path + "' starts with a slash. Leave it out: \"maps/forest.png\".", "path");
            foreach (var c in path)
                if (c < ' ' || c == 127) throw new ArgumentException("The game file name has a character that cannot be in a name.", "path");
            foreach (var part in path.Split('/'))
            {
                if (part.Length == 0) throw new ArgumentException("The game file name '" + path + "' has an empty part (two slashes in a row, or a slash at the end).", "path");
                if (part == "." || part == "..") throw new ArgumentException("The game file name '" + path + "' has a '" + part + "' part, which is not allowed.", "path");
            }
        }

        /// <summary>The path with each part URL-encoded and the slashes kept.</summary>
        public static string EncodePath(string path)
        {
            var parts = path.Split('/');
            var text = new StringBuilder();
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0) text.Append('/');
                text.Append(Uri.EscapeDataString(parts[i]));
            }
            return text.ToString();
        }
        #endregion

        #region the copies on the device
        public bool IsOnDevice(string path)
        {
            CheckPath(path);
            RequireSettings();
            return store.Has(path);
        }

        public bool DeleteFromDevice(string path)
        {
            CheckPath(path);
            RequireSettings();
            return store.Delete(path);
        }

        public void ClearDevice()
        {
            RequireSettings();
            store.Clear();
        }
        #endregion

        /// <summary>The file's full address with the file key in it (?key=), for loaders that take an
        /// address and cannot send a header.</summary>
        public async Task<string> GetUrl(string path)
        {
            CheckPath(path);
            RequireSettings();
            var a = await GetAccess(false);
            return a.Url + "/" + EncodePath(path) + "?key=" + Uri.EscapeDataString(a.Key);
        }

        public async Task<GameFuseFile> Download(string path, bool saveToDevice)
        {
            CheckPath(path);
            RequireSettings();

            string storedPath = null;
            string storedETag = null;
            if (saveToDevice && store.Usable)
            {
                var local = store.LocalPath(path); // also refuses names this device cannot hold
                if (File.Exists(local))
                {
                    storedPath = local;
                    storedETag = store.ETag(path);
                }
            }

            GameFuseFileHttpResponse answer;
            try
            {
                var a = await GetAccess(false);
                answer = await Request(a, path, storedETag);
                if (answer.Status == 401)
                {
                    // The developer may have made a new file key: get it again, once.
                    a = await GetAccess(true);
                    answer = await Request(a, path, storedETag);
                }
                if (answer.Status == 304 && (storedPath == null || !File.Exists(storedPath)))
                {
                    storedPath = null;
                    answer = await Request(a, path, null);
                }
            }
            catch (GameFuseApiException e) when (storedPath != null && IsTemporary((long)e.StatusCode))
            {
                // The key could not be fetched (offline at start, for example): the stored copy still works.
                return new GameFuseFile(path, null, storedPath, true);
            }

            if (answer.Status == 304) return new GameFuseFile(path, null, storedPath, true);

            if (answer.Status == 200)
            {
                var bytes = answer.Body ?? new byte[0];
                string localPath = null;
                if (saveToDevice && store.Usable)
                {
                    // A full or read-only device must not lose a download that worked.
                    try { localPath = store.Save(path, bytes, answer.ETag); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return new GameFuseFile(path, bytes, localPath, false);
            }

            if (storedPath != null && IsTemporary(answer.Status)) return new GameFuseFile(path, null, storedPath, true);
            throw Failure(path, answer);
        }

        #region requests
        private Task<GameFuseFileHttpResponse> Request(FilesAccess a, string path, string etag)
        {
            var headers = new Dictionary<string, string> { { KeyHeader, a.Key } };
            if (!string.IsNullOrEmpty(etag)) headers["If-None-Match"] = etag;
            return Get(a.Url + "/" + EncodePath(path), headers, DownloadTimeoutSeconds);
        }

        // A sender that throws is the same as a server that could not be reached.
        private async Task<GameFuseFileHttpResponse> Get(string url, Dictionary<string, string> headers, int timeoutSeconds)
        {
            try
            {
                return await http.Get(url, headers, timeoutSeconds) ?? new GameFuseFileHttpResponse();
            }
            catch (Exception)
            {
                return new GameFuseFileHttpResponse();
            }
        }

        // The file key and the files address come from the verify call. They are asked for once and
        // remembered; calls that start at the same time share one request.
        private Task<FilesAccess> GetAccess(bool again)
        {
            var current = access;
            if (current != null && !again && !current.IsFaulted && !current.IsCanceled) return current;
            var started = FetchAccess();
            access = started;
            return started;
        }

        private async Task<FilesAccess> FetchAccess()
        {
            var url = apiBaseUrl + "/games/verify?game_id=" + Uri.EscapeDataString(gameId) + "&game_token=" + Uri.EscapeDataString(gameApiKey);
            var answer = await Get(url, new Dictionary<string, string>(), KeyTimeoutSeconds);
            if (answer.Status == 0)
                throw new GameFuseApiException("Could not reach GameFuse to get this game's file key. Check the internet connection.", (HttpStatusCode)0);
            if (answer.Status == 401 || answer.Status == 404)
                throw new GameFuseApiException("GameFuse does not know this Game ID and API key. Check them in your GameFuse settings.", HttpStatusCode.Unauthorized);
            if (answer.Status != 200)
                throw new GameFuseApiException("Could not get this game's file key (GameFuse answered " + answer.Status + "). Try again in a moment.", (HttpStatusCode)answer.Status);

            string filesUrl = null;
            string filesKey = null;
            try
            {
                var json = GameFuseMultiplayerJson.Parse(Encoding.UTF8.GetString(answer.Body ?? new byte[0])) as Dictionary<string, object>;
                object value;
                if (json != null && json.TryGetValue("files_url", out value)) filesUrl = value as string;
                if (json != null && json.TryGetValue("files_key", out value)) filesKey = value as string;
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(filesUrl) || string.IsNullOrEmpty(filesKey))
                throw new GameFuseApiException("GameFuse did not give a file key for this game. Check that ApiBaseUrl in your GameFuse settings points at GameFuse.");
            return new FilesAccess { Url = filesUrl.TrimEnd('/'), Key = filesKey };
        }
        #endregion

        #region errors
        private void RequireSettings()
        {
            if (gameId.Length == 0 || gameApiKey.Length == 0)
                throw new GameFuseApiException("Set your Game ID and API key before using game files: call GameFuseSettings.Configure(gameId, gameApiKey), or fill in the GameFuse settings asset.", HttpStatusCode.BadRequest);
        }

        // Could not be reached, busy, or over a limit: worth using the copy on the device instead.
        private static bool IsTemporary(long status)
        {
            return status == 0 || status == 429 || status >= 500;
        }

        private static GameFuseApiException Failure(string path, GameFuseFileHttpResponse answer)
        {
            switch (answer.Status)
            {
                case 0:
                    return new GameFuseApiException("Could not reach GameFuse to download the game file '" + path + "'. Check the internet connection.", (HttpStatusCode)0);
                case 401:
                    return new GameFuseApiException("GameFuse did not accept this game's file key for '" + path + "'. Check the Game ID and API key in your GameFuse settings.", HttpStatusCode.Unauthorized);
                case 404:
                    return new GameFuseNotFoundException("There is no game file named '" + path + "'. Check the name on the Files tab of your game on the GameFuse dashboard.");
                case 410:
                    return new GameFuseApiException("The game file '" + path + "' was taken offline by GameFuse and cannot be downloaded.", HttpStatusCode.Gone);
                case 429:
                    int seconds;
                    var wait = int.TryParse(answer.RetryAfter, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds) && seconds > 0
                        ? "Try again in " + seconds + " seconds."
                        : "Try again later.";
                    return new GameFuseApiException("Too many game file downloads from this internet connection, or this game is over its download limit. " + wait, (HttpStatusCode)429);
                default:
                    return new GameFuseApiException("Could not download the game file '" + path + "' (GameFuse answered " + answer.Status + "). Try again in a moment.", (HttpStatusCode)answer.Status);
            }
        }
        #endregion
    }
}
