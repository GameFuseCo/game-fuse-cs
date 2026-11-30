using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GameFuseCSharp.Tests
{
    /// <summary>One thing a room told us.</summary>
    public class RoomEvent
    {
        public string Kind;      // message | players | reconnecting | reconnected | closed
        public string Type;      // message type, or the closed reason
        public object Data;      // message data, players list, or closed detail
        public override string ToString() { return Kind + " " + Type + " " + GameFuseMultiplayerJson.Serialize(Data is IReadOnlyList<GameFuseRoomPlayer> ? null : Data); }
    }

    /// <summary>Listens to every event of a room and lets a test wait for one.</summary>
    public class RoomRecorder
    {
        private readonly List<RoomEvent> events = new List<RoomEvent>();
        public GameFuseRoom Room { get; private set; }

        public RoomRecorder(GameFuseRoom room)
        {
            Room = room;
            room.OnMessage((type, data) => Add(new RoomEvent { Kind = "message", Type = type, Data = data }));
            room.OnPlayers(players => Add(new RoomEvent { Kind = "players", Data = players }));
            room.OnReconnecting(() => Add(new RoomEvent { Kind = "reconnecting" }));
            room.OnReconnected(() => Add(new RoomEvent { Kind = "reconnected" }));
            room.OnClosed((reason, detail) => Add(new RoomEvent { Kind = "closed", Type = reason, Data = detail }));
        }

        private void Add(RoomEvent e)
        {
            lock (events) events.Add(e);
        }

        public List<RoomEvent> All()
        {
            lock (events) return new List<RoomEvent>(events);
        }

        public async Task<RoomEvent> WaitFor(Func<RoomEvent, bool> match, string what, int timeoutMs = 10000, int skip = 0)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                var found = All().Where(match).Skip(skip).FirstOrDefault();
                if (found != null) return found;
                if (DateTime.UtcNow > until)
                {
                    throw new TimeoutException("Waited " + timeoutMs + " ms for " + what + ". Got: " + string.Join(" | ", All()));
                }
                await Task.Delay(20);
            }
        }

        public Task<RoomEvent> Message(string type, int timeoutMs = 10000, Func<object, bool> where = null)
        {
            return WaitFor(e => e.Kind == "message" && e.Type == type && (where == null || where(e.Data)), "message '" + type + "'", timeoutMs);
        }

        public Task<RoomEvent> Closed(int timeoutMs = 10000)
        {
            return WaitFor(e => e.Kind == "closed", "closed", timeoutMs);
        }

        public Task<RoomEvent> Kind(string kind, int timeoutMs = 10000)
        {
            return WaitFor(e => e.Kind == kind, kind, timeoutMs);
        }
    }

    public static class Values
    {
        public static IDictionary<string, object> Map(object value)
        {
            return (IDictionary<string, object>)value;
        }

        /// <summary>Deep equality for JSON-like values: any integer type equals the same long,
        /// any IDictionary/IEnumerable compares by content.</summary>
        public static bool DeepEqual(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNumber(a) && IsNumber(b)) return Convert.ToDouble(a) == Convert.ToDouble(b);
            if (a is string || b is string || a is bool || b is bool) return a.Equals(b);
            if (a is IDictionary da && b is IDictionary db)
            {
                if (da.Count != db.Count) return false;
                foreach (DictionaryEntry entry in da)
                {
                    var key = Convert.ToString(entry.Key);
                    if (!db.Contains(key) || !DeepEqual(entry.Value, db[key])) return false;
                }
                return true;
            }
            if (a is IEnumerable ea && b is IEnumerable eb)
            {
                var la = ea.Cast<object>().ToList();
                var lb = eb.Cast<object>().ToList();
                return la.Count == lb.Count && la.Zip(lb, DeepEqual).All(x => x);
            }
            return a.Equals(b);
        }

        private static bool IsNumber(object v)
        {
            return v is sbyte || v is byte || v is short || v is ushort || v is int || v is uint || v is long || v is ulong || v is float || v is double || v is decimal;
        }
    }
}
