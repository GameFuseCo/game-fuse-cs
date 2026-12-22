using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GameFuse.Config;
using UnityEngine;
using UnityEngine.Networking;

namespace GameFuse
{
    /// <summary>
    /// Downloads game files: the big files (map backgrounds, music, models) you uploaded on the Files
    /// tab of your game on the GameFuse dashboard or with "gamefuse files upload". A file comes back in
    /// memory, and a copy can be kept on the device so it is only downloaded again when it changed.
    /// Needs the Game ID and API key (GameFuseSettings); the game's file key is fetched for you.
    ///
    ///     var file = await GameFuseFiles.Download("maps/forest.png");                    // in memory
    ///     var saved = await GameFuseFiles.Download("music/theme.ogg", saveToDevice: true); // kept on the device
    /// </summary>
    public static class GameFuseFiles
    {
        private static GameFuseFileDownloader downloader;
        private static string builtFor;

        /// <summary>Seconds one file download may take before it is given up; 0 (the start value)
        /// means no limit, which suits big files on slow connections.</summary>
        public static int TimeoutSeconds { get; set; }

        /// <summary>
        /// Downloads one game file. With saveToDevice a copy is kept under
        /// Application.persistentDataPath/GameFuseFiles; the next call only asks GameFuse whether the
        /// file changed, and uses the copy when it did not or when GameFuse cannot be reached.
        /// Throws GameFuseApiException in plain words when the file does not exist, was taken offline,
        /// a download limit was reached, or the Game ID and API key are missing or wrong.
        /// </summary>
        /// <param name="path">The file's name on the Files tab, such as "maps/forest.png".</param>
        /// <param name="saveToDevice">True to keep a copy on the device.</param>
        public static Task<GameFuseFile> Download(string path, bool saveToDevice = false)
        {
            GameFuseFileDownloader.CheckPath(path);
            var download = Current().Download(path, saveToDevice);
#if UNITY_WEBGL && !UNITY_EDITOR
            if (saveToDevice) return KeptInBrowser(download);
#endif
#if (UNITY_IOS || UNITY_TVOS) && !UNITY_EDITOR
            if (saveToDevice) return KeptOutOfBackup(download);
#endif
            return download;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // In a WebGL build persistentDataPath is in memory until it is written to the browser's
        // IndexedDB. Unity only does that by itself when the page sets
        // config.autoSyncPersistentDataPath, so the package does it after each change.
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void GameFuseFiles_Sync();

        private static async Task<GameFuseFile> KeptInBrowser(Task<GameFuseFile> download)
        {
            var file = await download;
            KeepInBrowser();
            return file;
        }
#endif

#if (UNITY_IOS || UNITY_TVOS) && !UNITY_EDITOR
        // persistentDataPath is in the app's Documents folder, which iCloud backs up. Apple asks that
        // files an app can download again are kept out of the backup, so each saved copy is marked.
        private static async Task<GameFuseFile> KeptOutOfBackup(Task<GameFuseFile> download)
        {
            var file = await download;
            try
            {
                if (!string.IsNullOrEmpty(file.LocalPath))
                {
#if UNITY_IOS
                    UnityEngine.iOS.Device.SetNoBackupFlag(file.LocalPath);
#else
                    UnityEngine.tvOS.Device.SetNoBackupFlag(file.LocalPath);
#endif
                }
            }
            catch (Exception) { }
            return file;
        }
#endif

        private static void KeepInBrowser()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try { GameFuseFiles_Sync(); } catch (Exception) { }
#endif
        }

        /// <summary>True when a copy of this file is on the device (from a Download with saveToDevice).</summary>
        public static bool IsOnDevice(string path)
        {
            GameFuseFileDownloader.CheckPath(path);
            return Current().IsOnDevice(path);
        }

        /// <summary>Removes the copy of this file from the device. True when there was one.</summary>
        public static bool DeleteFromDevice(string path)
        {
            GameFuseFileDownloader.CheckPath(path);
            var deleted = Current().DeleteFromDevice(path);
            KeepInBrowser();
            return deleted;
        }

        /// <summary>Removes every copy of this game's files from the device.</summary>
        public static void ClearDevice()
        {
            Current().ClearDevice();
            KeepInBrowser();
        }

        /// <summary>
        /// The file's full address with the game's file key in it, for Unity loaders that take an
        /// address: UnityWebRequestTexture.GetTexture, UnityWebRequestAssetBundle.GetAssetBundle,
        /// UnityWebRequestMultimedia.GetAudioClip, VideoPlayer.url. Nothing is kept on the device.
        /// </summary>
        public static Task<string> GetUrl(string path)
        {
            GameFuseFileDownloader.CheckPath(path);
            return Current().GetUrl(path);
        }

        // One downloader per Game ID, API key and server; made again when GameFuseSettings changes.
        private static GameFuseFileDownloader Current()
        {
            var settings = GameFuseSettings.Current;
            var gameId = settings != null ? settings.GameId : null;
            var gameApiKey = settings != null ? settings.GameApiKey : null;
            var apiBaseUrl = settings != null ? settings.ApiBaseUrl : null;
            var key = gameId + "\n" + gameApiKey + "\n" + apiBaseUrl;
            if (downloader == null || builtFor != key)
            {
                string root = null;
                try
                {
                    var data = Application.persistentDataPath;
                    if (!string.IsNullOrEmpty(data)) root = Path.Combine(data, "GameFuseFiles");
                }
                catch (Exception) { }
                downloader = new GameFuseFileDownloader(new GameFuseUnityFileHttp(), apiBaseUrl, gameId, gameApiKey, root);
                builtFor = key;
            }
            downloader.DownloadTimeoutSeconds = TimeoutSeconds;
            return downloader;
        }

        // For "Enter Play Mode Options" with domain reload off: statics would otherwise survive.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            downloader = null;
            builtFor = null;
            TimeoutSeconds = 0;
        }
    }

    /// <summary>GET with UnityWebRequest. The answer comes on Unity's main thread through the
    /// request's completed event, so nothing here waits on a timer or a thread (WebGL has neither).</summary>
    internal class GameFuseUnityFileHttp : IGameFuseFileHttp
    {
        public Task<GameFuseFileHttpResponse> Get(string url, Dictionary<string, string> headers, int timeoutSeconds)
        {
            var done = new TaskCompletionSource<GameFuseFileHttpResponse>();
            UnityWebRequest request = null;
            try
            {
                request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET);
                request.downloadHandler = new DownloadHandlerBuffer();
                if (headers != null)
                    foreach (var header in headers) request.SetRequestHeader(header.Key, header.Value);
                if (timeoutSeconds > 0) request.timeout = timeoutSeconds;
                var sent = request;
                var operation = sent.SendWebRequest();
                operation.completed += _ =>
                {
                    var answer = new GameFuseFileHttpResponse();
                    try
                    {
                        answer.Status = sent.result == UnityWebRequest.Result.ConnectionError ? 0 : sent.responseCode;
                        answer.ETag = sent.GetResponseHeader("ETag");
                        answer.RetryAfter = sent.GetResponseHeader("Retry-After");
                        if (answer.Status == 200) answer.Body = sent.downloadHandler.data;
                    }
                    catch (Exception) { answer = new GameFuseFileHttpResponse(); }
                    try { sent.Dispose(); } catch { }
                    done.TrySetResult(answer);
                };
            }
            catch (Exception)
            {
                try { if (request != null) request.Dispose(); } catch { }
                done.TrySetResult(new GameFuseFileHttpResponse());
            }
            return done.Task;
        }
    }
}
