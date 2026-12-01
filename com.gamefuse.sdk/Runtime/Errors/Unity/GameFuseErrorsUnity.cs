using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameFuse.Config;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace GameFuse
{
    /// <summary>The Unity side of GameFuseErrors.CatchErrors / GameFuseErrors.SendError: hooks Unity's log and
    /// .NET's unhandled exception events, keeps the queue in persistentDataPath/GameFuse, and runs
    /// the queue (GameFuseErrorReporter) on the main thread through GameFuseErrorPump.</summary>
    internal static class GameFuseErrorsUnity
    {
        private static readonly object reporterLock = new object();
        private static GameFuseErrorReporter reporter;
        private static GameFuseErrorPump pump;
        private static int mainThreadId = -1;
        private static int quietDepth;              // main thread only: > 0 while our own code runs
        private static bool hooked;
        private static volatile bool captureLoggedErrors = true;
        private static string release;
        private static string os;
        private static string device;
        private static string scene;
        private static long? userId;
        private static string markerPath;
        private static readonly GameFuseErrorDedupe dedupe = new GameFuseErrorDedupe();

        // Also runs again when entering Play mode with domain reload turned off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Unhook();
            lock (reporterLock) reporter = null;
            pump = null;
            quietDepth = 0;
            captureLoggedErrors = true;
            release = null;
            scene = null;
            userId = null;
            markerPath = null;
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        private static bool OnMainThread
        {
            get { return mainThreadId == -1 || Thread.CurrentThread.ManagedThreadId == mainThreadId; }
        }

        private static GameFuseErrorReporter Reporter
        {
            get
            {
                lock (reporterLock)
                {
                    if (reporter == null)
                    {
                        reporter = new GameFuseErrorReporter(new GameFuseUnityErrorSender());
                        // Filled in full on the main thread (EnsureStarted); this covers events caught
                        // before that, e.g. SendError from another thread.
                        reporter.Environment = new GameFuseErrorEnvironment { Platform = "unity", Sdk = GameFuseErrorReporter.SdkName };
                    }
                    return reporter;
                }
            }
        }

        #region public calls (through GameFuseErrors)
        internal static void CatchErrors(string releaseName, bool logged)
        {
            try
            {
                if (!OnMainThread || !EnsureStarted()) return;
                release = string.IsNullOrEmpty(releaseName) ? null : releaseName;
                captureLoggedErrors = logged;
                RefreshEnvironment();
                if (hooked) return;
                hooked = true;
                Application.logMessageReceivedThreaded += OnLog;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
                Application.quitting += OnQuitting;
                if (UsesCrashMarker)
                {
                    markerPath = Path.Combine(Path.Combine(Application.persistentDataPath, "GameFuse"), "running");
                    if (GameFuseErrorCrashMarker.CheckAndSet(markerPath))
                        Reporter.Capture(GameFuseErrorEvent.Crash(GameFuseErrorCrashMarker.CrashMessage, true));
                }
            }
            catch
            {
                // never break the game
            }
        }

        internal static void SendError(Exception exception, Dictionary<string, object> context)
        {
            try
            {
                var r = Reporter;
                if (OnMainThread) EnsureStarted();
                r.Capture(GameFuseErrorEvent.FromException(exception, "error", true, context));
            }
            catch
            {
                // never break the game
            }
        }

        internal static void SendError(string message, Dictionary<string, object> context)
        {
            try
            {
                var r = Reporter;
                if (OnMainThread) EnsureStarted();
                r.Capture(GameFuseErrorEvent.FromMessage(message, "error", true, context));
            }
            catch
            {
                // never break the game
            }
        }
        #endregion

        #region start
        // Main thread only: makes the pump and loads the queue left from the last run.
        private static bool EnsureStarted()
        {
            // Edit mode (an editor script): no pump object in the scene, DontDestroyOnLoad would throw.
            if (!Application.isPlaying) return false;
            var r = Reporter;
            if (pump == null)
            {
                var go = new GameObject("GameFuseErrorPump");
                go.hideFlags = HideFlags.HideInHierarchy;
                UnityEngine.Object.DontDestroyOnLoad(go);
                pump = go.AddComponent<GameFuseErrorPump>();
            }
            if (!r.Started)
            {
                os = SystemInfo.operatingSystem;
                device = SystemInfo.deviceModel;
                scene = SceneManager.GetActiveScene().name;
                RefreshEnvironment();
                var settings = GameFuseSettings.Current;
                r.Url = GameFuseErrorReporter.ErrorsUrl(settings != null ? settings.ApiBaseUrl : null);
                var folder = Path.Combine(Application.persistentDataPath, "GameFuse");
                r.Start(new GameFuseErrorFileStore(Path.Combine(folder, "pending-errors.json")));
            }
            return true;
        }

        private static bool UsesCrashMarker
        {
            get
            {
#if UNITY_STANDALONE && !UNITY_EDITOR
                return true;    // desktop builds; mobile, WebGL and consoles kill games normally
#else
                return false;
#endif
            }
        }

        private static void RefreshEnvironment()
        {
            Reporter.Environment = new GameFuseErrorEnvironment
            {
                Platform = "unity",
                Sdk = GameFuseErrorReporter.SdkName,
                Release = release ?? Application.version,
                Os = os,
                Device = device,
                UserId = userId,
                Scene = scene,
            };
        }
        #endregion

        #region main thread (GameFuseErrorPump)
        internal static void Tick()
        {
            var r = reporter;
            if (r == null) return;
            quietDepth++;
            try
            {
                var settings = GameFuseSettings.Current;
                if (settings != null && !string.IsNullOrEmpty(settings.GameId) && !string.IsNullOrEmpty(settings.GameApiKey))
                {
                    r.SetGame(settings.GameId, settings.GameApiKey);
                }
                long? signedIn = null;
                var user = GameFuseUser.CurrentUser;
                if (user != null && user.IsAuthenticated()) signedIn = user.Id;
                if (signedIn != userId)
                {
                    userId = signedIn;
                    RefreshEnvironment();
                }
                r.Pump();
            }
            catch
            {
                // never break the game
            }
            finally
            {
                quietDepth--;
            }
        }

        internal static void SceneChanged(string name)
        {
            if (name == scene) return;
            scene = name;
            if (reporter != null) RefreshEnvironment();
        }

        internal static void SaveNow()
        {
            try
            {
                var r = reporter;
                if (r != null) r.SaveNow();
            }
            catch
            {
                // never break the game
            }
        }

        // Runs our own callbacks with log capture off for this thread (no reporting our own failures).
        internal static void RunQuietly(Action action)
        {
            quietDepth++;
            try
            {
                action();
            }
            catch
            {
                // never break the game
            }
            finally
            {
                quietDepth--;
            }
        }
        #endregion

        #region hooks
        private static void Unhook()
        {
            if (!hooked) return;
            hooked = false;
            Application.logMessageReceivedThreaded -= OnLog;
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            Application.quitting -= OnQuitting;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            try
            {
                bool isException = type == LogType.Exception;
                if (!isException && type != LogType.Error && type != LogType.Assert) return;
                if (!isException && !captureLoggedErrors) return;
                if (quietDepth > 0 && Thread.CurrentThread.ManagedThreadId == mainThreadId) return;
                if (condition != null && condition.IndexOf("/api/v3/errors", StringComparison.Ordinal) >= 0) return;
                var r = reporter;
                if (r == null) return;
                var e = GameFuseErrorEvent.FromLog(condition, stackTrace, isException);
                if (isException && dedupe.IsDuplicate(new[] { GameFuseErrorDedupe.Key(e.Type, e.Message) }, true)) return;
                r.Capture(e);
            }
            catch
            {
                // never break the game
            }
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
        {
            try
            {
                var r = reporter;
                if (r == null) return;
                // "exception", not "crash", even when IsTerminating: Unity's Mono sets it for any
                // exception escaping a thread, yet the game keeps running.
                var exception = args.ExceptionObject as Exception;
                if (exception != null && dedupe.IsDuplicate(GameFuseErrorDedupe.Keys(exception), false)) return;
                var e = exception != null
                    ? GameFuseErrorEvent.FromException(exception, "exception", false)
                    : GameFuseErrorEvent.FromMessage(Convert.ToString(args.ExceptionObject), "exception", false);
                r.Capture(e);
                if (args.IsTerminating) r.SaveNow(); // in case the process really is dying: write it down now
            }
            catch
            {
                // never break the game
            }
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs args)
        {
            try
            {
                var r = reporter;
                if (r == null || args.Exception == null) return;
                if (dedupe.IsDuplicate(GameFuseErrorDedupe.Keys(args.Exception), false)) return;
                r.Capture(GameFuseErrorEvent.FromException(args.Exception, "exception", false));
            }
            catch
            {
                // never break the game
            }
        }

        private static void OnQuitting()
        {
            SaveNow();
            if (markerPath != null) GameFuseErrorCrashMarker.Clear(markerPath);
        }
        #endregion
    }

    /// <summary>Sends a batch with UnityWebRequest (works in WebGL builds too).</summary>
    internal class GameFuseUnityErrorSender : IGameFuseErrorSender
    {
        public void Send(string url, string body, Action<long> done)
        {
            UnityWebRequest request = null;
            try
            {
                request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)) { contentType = "application/json" };
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 30;
                var sent = request;
                var operation = sent.SendWebRequest();
                operation.completed += _ =>
                {
                    long status = 0;
                    try { status = sent.responseCode; } catch { }
                    try { sent.Dispose(); } catch { }
                    GameFuseErrorsUnity.RunQuietly(() => done(status));
                };
            }
            catch
            {
                try { if (request != null) request.Dispose(); } catch { }
                GameFuseErrorsUnity.RunQuietly(() => done(0));
            }
        }
    }
}
