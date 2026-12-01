using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseErrorReporter</c> is the queue behind GameFuseErrors.CatchErrors and
    /// GameFuseErrors.SendError, in plain C# (no UnityEngine) so it is tested outside Unity.
    /// <list type="bullet">
    /// <item>Capture() may be called from any thread. It drops floods (30 a minute, the same type +
    /// message 5 a minute) and adds the event to the queue (at most 50, the oldest are dropped).</item>
    /// <item>Pump() runs on one thread (Unity: the main thread, every frame). It saves the queue when it
    /// changed, then, once the game id and token are known, sends up to 25 events about 2 seconds after
    /// the first one (a crash at once).</item>
    /// <item>202, 400 and 401 answers remove the sent events; 401 also stops sending for this session.
    /// 429, 5xx and network errors keep them for the next event or the next start.</item>
    /// </list>
    /// Nothing in here throws to the caller.</summary>
    internal class GameFuseErrorReporter
    {
        /// <summary>Keep the same as "version" in com.gamefuse.sdk/package.json (a test checks it).</summary>
        internal const string SdkVersion = "2.0.0";
        internal const string SdkName = "game-fuse-cs " + SdkVersion;

        internal TimeSpan BatchDelay = TimeSpan.FromSeconds(2);
        internal int MaxQueued = 50;
        internal int MaxPerRequest = 25;
        internal int MaxPerMinute = 30;
        internal int MaxSamePerMinute = 5;

        private readonly object gate = new object();
        private readonly IGameFuseErrorSender sender;
        private readonly Func<DateTime> clock;

        private readonly List<GameFuseErrorEvent> queue = new List<GameFuseErrorEvent>();
        private IGameFuseErrorStore store;
        private bool dirty;

        private string gameId;
        private string gameToken;
        private string url;

        private List<GameFuseErrorEvent> inFlight;
        private bool capturedDuringSend;
        private bool stopped;
        private DateTime? nextSendAt;

        private readonly Queue<DateTime> recent = new Queue<DateTime>();
        private readonly Dictionary<string, Queue<DateTime>> recentSame = new Dictionary<string, Queue<DateTime>>();

        private volatile GameFuseErrorEnvironment environment;

        public GameFuseErrorReporter(IGameFuseErrorSender sender, Func<DateTime> clock = null)
        {
            this.sender = sender;
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        #region settings
        /// <summary>Filled into every new event (platform, sdk, release, os, device, user, scene).</summary>
        internal GameFuseErrorEnvironment Environment
        {
            get { return environment; }
            set { environment = value; }
        }

        /// <summary>The full address to POST to, e.g. https://gamefuse.co/api/v3/errors.</summary>
        internal string Url
        {
            get { lock (gate) return url; }
            set { lock (gate) url = value; }
        }

        /// <summary>The game id and API key from GameFuseSettings. Until both are known nothing is sent.</summary>
        internal void SetGame(string id, string token)
        {
            lock (gate)
            {
                gameId = id;
                gameToken = token;
            }
        }

        internal bool Started { get { lock (gate) return store != null; } }
        internal bool Stopped { get { lock (gate) return stopped; } }
        internal bool Sending { get { lock (gate) return inFlight != null; } }
        internal int QueuedCount { get { lock (gate) return queue.Count; } }

        internal List<GameFuseErrorEvent> QueuedEvents
        {
            get { lock (gate) return new List<GameFuseErrorEvent>(queue); }
        }
        #endregion

        #region start
        /// <summary>Reads the queue left from the last run (marked from_last_session) and sends it
        /// on the next Pump. Only the first call does anything.</summary>
        internal void Start(IGameFuseErrorStore saveTo)
        {
            if (saveTo == null) return;
            lock (gate)
            {
                if (store != null) return;
                store = saveTo;
                var left = ReadSaved(saveTo);
                foreach (var e in left) e.FromLastSession = true;
                queue.InsertRange(0, left);
                TrimQueue();
                if (queue.Count > 0)
                {
                    nextSendAt = clock();
                    dirty = true;
                }
            }
        }

        private static List<GameFuseErrorEvent> ReadSaved(IGameFuseErrorStore saveTo)
        {
            var events = new List<GameFuseErrorEvent>();
            try
            {
                var json = saveTo.Read();
                if (string.IsNullOrEmpty(json)) return events;
                var list = GameFuseMultiplayerJson.Parse(json) as List<object>;
                if (list == null) return events;
                foreach (var item in list)
                {
                    var e = GameFuseErrorEvent.FromDictionary(item);
                    if (e != null) events.Add(e);
                }
            }
            catch
            {
                // a broken file is skipped; it is overwritten on the next save
            }
            return events;
        }
        #endregion

        #region capture
        /// <summary>Adds an event to the queue. Any thread. Returns false if it was dropped by the
        /// flood limits.</summary>
        internal bool Capture(GameFuseErrorEvent e)
        {
            if (e == null) return false;
            try
            {
                var env = environment;
                if (env != null) env.Fill(e);
                e.Normalize();
                lock (gate)
                {
                    var now = clock();
                    if (!AllowedByLimits(e, now)) return false;
                    if (e.OccurredAt == null) e.OccurredAt = GameFuseErrorEvent.IsoTime(now);
                    queue.Add(e);
                    TrimQueue();
                    dirty = true;
                    var due = e.Level == "crash" ? now : now + BatchDelay;
                    if (!nextSendAt.HasValue || due < nextSendAt.Value) nextSendAt = due;
                    if (inFlight != null) capturedDuringSend = true;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private bool AllowedByLimits(GameFuseErrorEvent e, DateTime now)
        {
            var since = now - TimeSpan.FromMinutes(1);
            Prune(recent, since);
            if (recent.Count >= MaxPerMinute) return false;

            Queue<DateTime> same;
            var key = e.LimitKey;
            if (!recentSame.TryGetValue(key, out same))
            {
                if (recentSame.Count > 200) ForgetQuietKeys(since);
                same = new Queue<DateTime>();
                recentSame[key] = same;
            }
            Prune(same, since);
            if (same.Count >= MaxSamePerMinute) return false;

            recent.Enqueue(now);
            same.Enqueue(now);
            return true;
        }

        private static void Prune(Queue<DateTime> times, DateTime since)
        {
            while (times.Count > 0 && times.Peek() <= since) times.Dequeue();
        }

        private void ForgetQuietKeys(DateTime since)
        {
            var quiet = new List<string>();
            foreach (var pair in recentSame)
            {
                Prune(pair.Value, since);
                if (pair.Value.Count == 0) quiet.Add(pair.Key);
            }
            foreach (var key in quiet) recentSame.Remove(key);
        }

        private void TrimQueue()
        {
            if (queue.Count > MaxQueued) queue.RemoveRange(0, queue.Count - MaxQueued);
        }
        #endregion

        #region save and send
        /// <summary>Writes the queue now, from any thread (used when the game is dying or quitting).</summary>
        internal void SaveNow()
        {
            lock (gate)
            {
                Save();
            }
        }

        // Call with the lock held.
        private void Save()
        {
            if (store == null) return;
            try
            {
                var list = new List<object>(queue.Count);
                foreach (var e in queue) list.Add(e.ToDictionary());
                store.Write(GameFuseMultiplayerJson.Serialize(list));
                dirty = false;
            }
            catch
            {
                // never break the game; tried again on the next change
            }
        }

        /// <summary>Saves the queue if it changed, then sends a batch when one is due. Call often from
        /// one thread (Unity: every frame on the main thread).</summary>
        internal void Pump()
        {
            List<GameFuseErrorEvent> batch;
            string body;
            string sendTo;
            lock (gate)
            {
                if (store == null) return;
                if (dirty) Save();
                if (stopped || inFlight != null) return;
                if (string.IsNullOrEmpty(gameId) || string.IsNullOrEmpty(gameToken) || string.IsNullOrEmpty(url)) return;
                if (!nextSendAt.HasValue || clock() < nextSendAt.Value) return;
                if (queue.Count == 0)
                {
                    nextSendAt = null;
                    return;
                }
                batch = queue.GetRange(0, Math.Min(MaxPerRequest, queue.Count));
                try
                {
                    body = BuildBody(gameId, gameToken, batch);
                }
                catch
                {
                    queue.RemoveRange(0, batch.Count); // cannot be written; drop rather than loop on it
                    dirty = true;
                    return;
                }
                sendTo = url;
                inFlight = batch;
                capturedDuringSend = false;
                nextSendAt = null;
            }

            try
            {
                sender.Send(sendTo, body, status => OnSent(batch, status));
            }
            catch
            {
                OnSent(batch, 0);
            }
        }

        private void OnSent(List<GameFuseErrorEvent> batch, long status)
        {
            try
            {
                lock (gate)
                {
                    if (inFlight != batch) return; // already answered
                    inFlight = null;
                    var now = clock();
                    if ((status >= 200 && status < 300) || status == 400 || status == 401)
                    {
                        var sent = new HashSet<GameFuseErrorEvent>(batch);
                        queue.RemoveAll(sent.Contains);
                        dirty = true;
                        if (status == 401) stopped = true;
                        if (queue.Count > 0 && !stopped)
                        {
                            // More waiting: send the rest now (events caught meanwhile keep their delay).
                            if (!capturedDuringSend || !nextSendAt.HasValue) nextSendAt = now;
                        }
                        Save();
                    }
                    else
                    {
                        // 429, 5xx, network: keep them; try again with the next event or the next start.
                        if (!capturedDuringSend) nextSendAt = null;
                    }
                }
            }
            catch
            {
                // never break the game
            }
        }

        /// <summary>"https://gamefuse.co/api/v3" (GameFuseSettings.ApiBaseUrl) -> "https://gamefuse.co/api/v3/errors".</summary>
        internal static string ErrorsUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return "https://gamefuse.co/api/v3/errors";
            var at = baseUrl.IndexOf("/api/", StringComparison.Ordinal);
            var root = at > 0 ? baseUrl.Substring(0, at) : baseUrl.TrimEnd('/');
            return root + "/api/v3/errors";
        }

        internal static string BuildBody(string gameId, string gameToken, List<GameFuseErrorEvent> events)
        {
            long numericId;
            object id = long.TryParse(gameId, NumberStyles.Integer, CultureInfo.InvariantCulture, out numericId) ? (object)numericId : gameId;
            var list = new List<object>(events.Count);
            foreach (var e in events) list.Add(e.ToDictionary());
            return GameFuseMultiplayerJson.Serialize(new Dictionary<string, object>
            {
                { "game_id", id },
                { "game_token", gameToken },
                { "events", list },
            });
        }
        #endregion
    }
}
