using System;
using System.IO;
using System.Text;

namespace GameFuseCSharp
{
    /// <summary>Where the error queue is saved between runs.</summary>
    internal interface IGameFuseErrorStore
    {
        /// <summary>The saved queue as JSON, or null if there is none.</summary>
        string Read();
        void Write(string json);
    }

    /// <summary>Sends one batch. Must call done exactly once, with the HTTP status (0 for a network
    /// error), on the thread that pumps the reporter.</summary>
    internal interface IGameFuseErrorSender
    {
        void Send(string url, string body, Action<long> done);
    }

    /// <summary>Saves the queue in a file (Unity: persistentDataPath/GameFuse/pending-errors.json).</summary>
    internal class GameFuseErrorFileStore : IGameFuseErrorStore
    {
        private readonly string path;

        public GameFuseErrorFileStore(string path)
        {
            this.path = path;
        }

        public string Read()
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }

        public void Write(string json)
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, json, Encoding.UTF8);
        }
    }

    /// <summary>The "game is running" marker for desktop builds: left behind when the game does not
    /// close cleanly, so the next start can report a crash.</summary>
    internal static class GameFuseErrorCrashMarker
    {
        internal const string CrashMessage = "The game closed unexpectedly last time";

        /// <summary>Returns true if the marker from the last run is still there, then (re)writes it
        /// for this run. Never throws.</summary>
        internal static bool CheckAndSet(string path)
        {
            bool wasLeft = false;
            try
            {
                wasLeft = File.Exists(path);
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(path, GameFuseErrorEvent.IsoTime(DateTime.UtcNow), Encoding.UTF8);
            }
            catch
            {
                // never break the game
            }
            return wasLeft;
        }

        /// <summary>Removes the marker when the game closes cleanly. Never throws.</summary>
        internal static void Clear(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // never break the game
            }
        }
    }
}
