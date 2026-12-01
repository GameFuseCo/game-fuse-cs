using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GameFuseCSharp
{
    /// <summary>One error, exception or crash for POST /api/v3/errors. Plain C# (no UnityEngine),
    /// so it is tested outside Unity. Field names and limits follow the GameFuse errors contract.</summary>
    internal class GameFuseErrorEvent
    {
        internal const int MaxMessage = 1000;
        internal const int MaxType = 200;
        internal const int MaxStack = 16000;
        internal const int MaxShort = 200;
        internal const int MaxContextBytes = 4096;

        public string Level;            // "error", "exception" or "crash"
        public string Type;
        public string Message;
        public string Stack;
        public bool Handled;
        public string Platform;
        public string Sdk;
        public string Release;
        public string Os;
        public string Device;
        public long? UserId;
        public string OccurredAt;       // ISO 8601, UTC
        public bool FromLastSession;
        public Dictionary<string, object> Context;
        public string Fingerprint;

        /// <summary>Key for the "same type + message at most 5 a minute" limit.</summary>
        internal string LimitKey { get { return (Type ?? "") + "\n" + (Message ?? ""); } }

        internal static string IsoTime(DateTime utc)
        {
            return utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        #region building
        /// <summary>From an exception object (SendError, AppDomain / TaskScheduler handlers).</summary>
        internal static GameFuseErrorEvent FromException(Exception exception, string level, bool handled, Dictionary<string, object> context = null)
        {
            if (exception == null) return FromMessage("null exception", level, handled, context);
            var e = Unwrap(exception);
            var stack = e.StackTrace;
            if (e.InnerException != null)
                stack = (stack ?? "") + "\n--- inner exception ---\n" + e.InnerException;
            if (string.IsNullOrEmpty(stack)) stack = CurrentStack(); // an exception made but never thrown
            return new GameFuseErrorEvent
            {
                Level = level,
                Type = e.GetType().Name,
                Message = string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message,
                Stack = stack,
                Handled = handled,
                Context = context,
            };
        }

        /// <summary>From text only (SendError(string)); the stack is where it was called from.</summary>
        internal static GameFuseErrorEvent FromMessage(string message, string level, bool handled, Dictionary<string, object> context = null)
        {
            return new GameFuseErrorEvent
            {
                Level = level,
                Message = string.IsNullOrEmpty(message) ? "(no message)" : message,
                Stack = CurrentStack(),
                Handled = handled,
                Context = context,
            };
        }

        private static readonly Regex TypePrefix = new Regex(@"^([A-Za-z_][A-Za-z0-9_.`+]*): (.*)$", RegexOptions.Singleline);
        private static readonly Regex BareTypeName = new Regex(@"^[A-Za-z_][A-Za-z0-9_.`+]*$");

        /// <summary>From a Unity log message. Exceptions are logged as "Type: message"; the type is
        /// taken from that. Logged errors (Debug.LogError, asserts) keep their whole text as the message.</summary>
        internal static GameFuseErrorEvent FromLog(string condition, string stackTrace, bool isException)
        {
            string type = null;
            string message = condition ?? "";
            if (isException)
            {
                var match = TypePrefix.Match(message);
                if (match.Success)
                {
                    type = ShortTypeName(match.Groups[1].Value);
                    message = match.Groups[2].Value;
                }
                else if (BareTypeName.IsMatch(message) && message.EndsWith("Exception", StringComparison.Ordinal))
                {
                    type = ShortTypeName(message); // "SomeException" with no message
                }
            }
            if (string.IsNullOrEmpty(message)) message = type ?? "(no message)";
            return new GameFuseErrorEvent
            {
                Level = isException ? "exception" : "error",
                Type = type,
                Message = message,
                Stack = string.IsNullOrEmpty(stackTrace) ? null : stackTrace,
                Handled = false,
            };
        }

        internal static GameFuseErrorEvent Crash(string message, bool fromLastSession)
        {
            return new GameFuseErrorEvent
            {
                Level = "crash",
                Message = message,
                Handled = false,
                FromLastSession = fromLastSession,
            };
        }

        // System.NullReferenceException -> NullReferenceException
        private static string ShortTypeName(string name)
        {
            var dot = name.LastIndexOf('.');
            return dot >= 0 && dot < name.Length - 1 ? name.Substring(dot + 1) : name;
        }

        // A single AggregateException (tasks) is reported as the exception inside it.
        private static Exception Unwrap(Exception e)
        {
            for (int i = 0; i < 5; i++)
            {
                var aggregate = e as AggregateException;
                if (aggregate == null || aggregate.InnerExceptions.Count != 1) break;
                e = aggregate.InnerExceptions[0];
            }
            return e;
        }

        private static string CurrentStack()
        {
            try
            {
                var lines = new System.Diagnostics.StackTrace(true).ToString().Split('\n');
                var output = new StringBuilder();
                foreach (var line in lines)
                {
                    // Leave out the error catcher's own frames.
                    if (line.Contains("GameFuseError") || line.Contains("GameFuse.SendError") || line.Contains("GameFuseErrors")) continue;
                    output.Append(line.TrimEnd('\r')).Append('\n');
                }
                var text = output.ToString().TrimEnd('\n');
                return text.Length == 0 ? null : text;
            }
            catch
            {
                return null;
            }
        }
        #endregion

        #region limits
        /// <summary>Cuts fields to the contract's sizes and makes the context safe to write as JSON
        /// (dropped when bigger than 4 KB).</summary>
        internal void Normalize()
        {
            if (Level != "error" && Level != "exception" && Level != "crash") Level = "error";
            Message = Cut(string.IsNullOrEmpty(Message) ? "(no message)" : Message, MaxMessage);
            Type = Cut(Type, MaxType);
            Stack = Cut(Stack, MaxStack);
            Os = Cut(Os, MaxShort);
            Device = Cut(Device, MaxShort);
            Release = Cut(Release, MaxShort);
            Sdk = Cut(Sdk, MaxShort);
            Platform = Cut(Platform, MaxShort);
            Fingerprint = Cut(Fingerprint, MaxShort);
            if (Context != null)
            {
                try
                {
                    var safe = SafeMap(Context, 0);
                    Context = Encoding.UTF8.GetByteCount(GameFuseMultiplayerJson.Serialize(safe)) > MaxContextBytes ? null : safe;
                }
                catch
                {
                    Context = null;
                }
            }
        }

        private static string Cut(string text, int max)
        {
            if (text == null) return null;
            return text.Length > max ? text.Substring(0, max) : text;
        }

        // Copies the context into values the JSON writer understands; anything else becomes its ToString().
        private static Dictionary<string, object> SafeMap(IDictionary map, int depth)
        {
            var copy = new Dictionary<string, object>();
            foreach (DictionaryEntry entry in map)
            {
                var key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture);
                if (key != null) copy[key] = SafeValue(entry.Value, depth + 1);
            }
            return copy;
        }

        private static object SafeValue(object value, int depth)
        {
            switch (value)
            {
                case null:
                case bool _:
                case string _:
                case sbyte _: case byte _: case short _: case ushort _:
                case int _: case uint _: case long _: case ulong _:
                case float _: case double _: case decimal _:
                    return value;
                case IDictionary map:
                    return depth > 4 ? (object)map.ToString() : SafeMap(map, depth);
                case IEnumerable list:
                {
                    if (depth > 4) return list.ToString();
                    var items = new List<object>();
                    foreach (var item in list) items.Add(SafeValue(item, depth + 1));
                    return items;
                }
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }
        #endregion

        #region JSON
        internal Dictionary<string, object> ToDictionary()
        {
            var map = new Dictionary<string, object>
            {
                { "level", Level },
                { "message", Message },
                { "handled", Handled },
                { "from_last_session", FromLastSession },
            };
            if (Type != null) map["type"] = Type;
            if (Stack != null) map["stack"] = Stack;
            if (Platform != null) map["platform"] = Platform;
            if (Sdk != null) map["sdk"] = Sdk;
            if (Release != null) map["release"] = Release;
            if (Os != null) map["os"] = Os;
            if (Device != null) map["device"] = Device;
            if (UserId.HasValue) map["user_id"] = UserId.Value;
            if (OccurredAt != null) map["occurred_at"] = OccurredAt;
            if (Context != null) map["context"] = Context;
            if (Fingerprint != null) map["fingerprint"] = Fingerprint;
            return map;
        }

        /// <summary>Reads one event back from the saved queue; null if it is not usable.</summary>
        internal static GameFuseErrorEvent FromDictionary(object value)
        {
            var map = value as Dictionary<string, object>;
            if (map == null) return null;
            var e = new GameFuseErrorEvent
            {
                Level = Text(map, "level"),
                Type = Text(map, "type"),
                Message = Text(map, "message"),
                Stack = Text(map, "stack"),
                Handled = Flag(map, "handled"),
                Platform = Text(map, "platform"),
                Sdk = Text(map, "sdk"),
                Release = Text(map, "release"),
                Os = Text(map, "os"),
                Device = Text(map, "device"),
                OccurredAt = Text(map, "occurred_at"),
                FromLastSession = Flag(map, "from_last_session"),
                Fingerprint = Text(map, "fingerprint"),
            };
            object userId;
            if (map.TryGetValue("user_id", out userId) && userId is long id) e.UserId = id;
            object context;
            if (map.TryGetValue("context", out context)) e.Context = context as Dictionary<string, object>;
            if (string.IsNullOrEmpty(e.Message) || string.IsNullOrEmpty(e.Level)) return null;
            return e;
        }

        private static string Text(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value as string : null;
        }

        private static bool Flag(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) && value is bool b && b;
        }
        #endregion
    }

    /// <summary>What every event is filled with: where it runs and who is playing. The Unity layer
    /// swaps in a new one when the scene or signed-in player changes.</summary>
    internal class GameFuseErrorEnvironment
    {
        public string Platform;
        public string Sdk;
        public string Release;
        public string Os;
        public string Device;
        public long? UserId;
        public string Scene;

        internal void Fill(GameFuseErrorEvent e)
        {
            if (e.Platform == null) e.Platform = Platform;
            if (e.Sdk == null) e.Sdk = Sdk;
            if (e.Release == null) e.Release = Release;
            if (e.Os == null) e.Os = Os;
            if (e.Device == null) e.Device = Device;
            if (e.FromLastSession) return; // the player and scene are this run's, not the one it happened in
            if (!e.UserId.HasValue) e.UserId = UserId;
            if (Scene != null)
            {
                var context = e.Context != null ? new Dictionary<string, object>(e.Context) : new Dictionary<string, object>();
                if (!context.ContainsKey("scene")) context["scene"] = Scene;
                e.Context = context;
            }
        }
    }
    /// <summary>Unity logs an exception thrown on another thread (or in a task) itself, and .NET also
    /// raises AppDomain.UnhandledException / TaskScheduler.UnobservedTaskException for it, so the
    /// error catcher hears the same exception twice. This drops the second one: an exception seen by
    /// one hook is skipped if the other hook reported the same type + message a few seconds earlier.
    /// Any thread.</summary>
    internal class GameFuseErrorDedupe
    {
        private struct Seen
        {
            public string Key;
            public bool FromLog;
            public DateTime At;
        }

        internal TimeSpan Window = TimeSpan.FromSeconds(5);
        private const int MaxRemembered = 20;
        private readonly object gate = new object();
        private readonly List<Seen> recent = new List<Seen>();
        private readonly Func<DateTime> clock;

        public GameFuseErrorDedupe(Func<DateTime> clock = null)
        {
            this.clock = clock ?? (() => DateTime.UtcNow);
        }

        internal static string Key(string type, string message)
        {
            message = message ?? "";
            if (message.Length > 200) message = message.Substring(0, 200);
            return (type ?? "") + "\n" + message.Trim();
        }

        /// <summary>Keys for an exception: itself and, for an AggregateException holding one
        /// exception, the one inside (Unity may log either).</summary>
        internal static List<string> Keys(Exception exception)
        {
            var keys = new List<string>();
            var e = exception;
            for (int i = 0; e != null && i < 5; i++)
            {
                keys.Add(Key(e.GetType().Name, string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message));
                var aggregate = e as AggregateException;
                e = aggregate != null && aggregate.InnerExceptions.Count == 1 ? aggregate.InnerExceptions[0] : null;
            }
            return keys;
        }

        /// <summary>True if the other hook reported one of these keys within the window (that report
        /// is then used up). Otherwise remembers them for this hook and returns false.</summary>
        internal bool IsDuplicate(IList<string> keys, bool fromLog)
        {
            if (keys == null || keys.Count == 0) return false;
            lock (gate)
            {
                var now = clock();
                recent.RemoveAll(s => now - s.At > Window);
                for (int i = 0; i < recent.Count; i++)
                {
                    if (recent[i].FromLog != fromLog && keys.Contains(recent[i].Key))
                    {
                        recent.RemoveAt(i);
                        return true;
                    }
                }
                foreach (var key in keys) recent.Add(new Seen { Key = key, FromLog = fromLog, At = now });
                if (recent.Count > MaxRemembered) recent.RemoveRange(0, recent.Count - MaxRemembered);
                return false;
            }
        }
    }
}
