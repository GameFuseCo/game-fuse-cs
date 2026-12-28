using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseRoomPlayer</c> is one player in a room: their GameFuse
    /// user id, name, seat (0, 1, 2… in join order) and whether they are connected.</summary>
    public class GameFuseRoomPlayer
    {
        public long Id { get; private set; }
        public string Name { get; private set; }
        public int Seat { get; private set; }
        /// <summary>False while their connection is down and their seat is held. Always true for room.Me.</summary>
        public bool Connected { get; private set; }
        /// <summary>What the player passed as options when joining, when the room code tells it
        /// (GameFuse's relay room does). Never null; empty when the room does not say.</summary>
        public IDictionary<string, object> Options { get; private set; }

        public GameFuseRoomPlayer(long id, string name, int seat, bool connected, IDictionary<string, object> options = null)
        {
            Id = id;
            Name = name;
            Seat = seat;
            Connected = connected;
            Options = options ?? new Dictionary<string, object>();
        }

        internal static GameFuseRoomPlayer From(object value)
        {
            var map = value as IDictionary<string, object>;
            if (map == null) return null;
            object id, name, seat, connected, options;
            map.TryGetValue("options", out options);
            map.TryGetValue("id", out id);
            map.TryGetValue("name", out name);
            map.TryGetValue("seat", out seat);
            bool isConnected = !map.TryGetValue("connected", out connected) || !(connected is bool) || (bool)connected;
            return new GameFuseRoomPlayer(ToLong(id), name as string, (int)ToLong(seat), isConnected, options as IDictionary<string, object>);
        }

        internal static long ToLong(object value)
        {
            if (value == null) return 0;
            if (value is long l) return l;
            if (value is double d) return (long)d;
            if (value is string s)
            {
                long parsed;
                return long.TryParse(s, out parsed) ? parsed : 0;
            }
            try { return Convert.ToInt64(value); } catch (Exception) { return 0; }
        }

        public override string ToString()
        {
            return "GameFuseRoomPlayer(id " + Id + ", " + Name + ", seat " + Seat + (Connected ? "" : ", disconnected") + ")";
        }
    }

    /// <summary>Class <c>GameFuseRoom</c> is a multiplayer room you are in. Get one from
    /// GameFuseMultiplayer.JoinQueue, CreateRoom, JoinRoom or Resume.
    ///
    /// Events (each On… method returns an Action that removes the listener):
    ///   OnMessage(type, data)   something the room code sent
    ///   OnPlayers(players)      the player list changed (also called at once with the latest list)
    ///   OnReconnecting()        your connection dropped; the client is getting you back in
    ///   OnReconnected()         you are back in
    ///   OnClosed(reason, detail) reason: "ended" | "kicked" | "lost" | "left" | "error" | "no_match"
    ///
    /// Events run where GameFuseMultiplayer.DispatchEvents() is called (on Unity's main thread
    /// with the GameFuseMultiplayerUnity helper), or at once on a background thread if the
    /// GameFuseMultiplayer was made with DispatchImmediately = true.
    /// </summary>
    public class GameFuseRoom : IGameFuseConnectionListener
    {
        private static readonly double[] RetrySeconds = { 0.5, 1, 2, 3, 4, 5 };
        // The server can take a few seconds to notice a silent connection; keep trying this much longer than reconnectSeconds.
        private const double ServerNoticeSeconds = 6;
        private const int BufferedMessagesMax = 200;

        #region public state
        /// <summary>The room's 6-character code. Share it so friends can JoinRoom(code).</summary>
        public string Code { get; private set; }
        /// <summary>You: { Id, Name, Seat }.</summary>
        public GameFuseRoomPlayer Me { get; private set; }
        /// <summary>The latest player list delivered by the OnPlayers event (null before the first).</summary>
        public IReadOnlyList<GameFuseRoomPlayer> Players { get; private set; }
        /// <summary>How long the server holds your seat after a drop.</summary>
        public int ReconnectSeconds { get; private set; }
        public bool IsReconnecting { get { return reconnecting; } }
        public bool IsClosed { get { return closed; } }
        #endregion

        private readonly GameFuseMultiplayer owner;
        private readonly string hostUrl;
        private readonly object stateLock = new object();
        private readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly List<Action<string, object>> messageListeners = new List<Action<string, object>>();
        private readonly List<Action<IReadOnlyList<GameFuseRoomPlayer>>> playersListeners = new List<Action<IReadOnlyList<GameFuseRoomPlayer>>>();
        private readonly List<Action> reconnectingListeners = new List<Action>();
        private readonly List<Action> reconnectedListeners = new List<Action>();
        private readonly List<Action<string, string>> closedListeners = new List<Action<string, string>>();
        private readonly List<KeyValuePair<string, object>> unheardMessages = new List<KeyValuePair<string, object>>();

        private GameFuseColyseusConnection inner;
        private int bridgeRoomId = -1; // set when the room lives in a bridge (Unity WebGL)
        private volatile bool reconnecting;
        private volatile bool closed;
        private string closeDetail;
        private string byeReason; // from the server's "bye": why it is about to close the socket

        internal GameFuseRoom(GameFuseMultiplayer owner, string hostUrl)
        {
            this.owner = owner;
            this.hostUrl = hostUrl;
        }

        internal Task Ready { get { return ready.Task; } }
        internal string HostUrl { get { return hostUrl; } }

        #region listeners
        /// <summary>Messages from the room code: (type, data). data is null, bool, long, double, string,
        /// List&lt;object&gt; or Dictionary&lt;string, object&gt;. Messages that arrived before the first
        /// listener was added are delivered to it at once.</summary>
        public Action OnMessage(Action<string, object> listener)
        {
            if (listener == null) throw new ArgumentNullException("listener");
            List<KeyValuePair<string, object>> unheard = null;
            lock (stateLock)
            {
                messageListeners.Add(listener);
                if (unheardMessages.Count > 0)
                {
                    unheard = new List<KeyValuePair<string, object>>(unheardMessages);
                    unheardMessages.Clear();
                }
            }
            if (unheard != null) foreach (var m in unheard) Call(() => listener(m.Key, m.Value));
            return () => { lock (stateLock) messageListeners.Remove(listener); };
        }

        /// <summary>The player list, whenever it changes. Called at once with the latest list if there is one.</summary>
        public Action OnPlayers(Action<IReadOnlyList<GameFuseRoomPlayer>> listener)
        {
            if (listener == null) throw new ArgumentNullException("listener");
            lock (stateLock) playersListeners.Add(listener);
            var latest = Players;
            if (latest != null) Call(() => listener(latest));
            return () => { lock (stateLock) playersListeners.Remove(listener); };
        }

        public Action OnReconnecting(Action listener)
        {
            return AddListener(reconnectingListeners, listener);
        }

        public Action OnReconnected(Action listener)
        {
            return AddListener(reconnectedListeners, listener);
        }

        /// <summary>(reason, detail). reason is "ended" | "kicked" | "lost" (could not get back in time) |
        /// "left" | "error" | "no_match" (nobody else joined in time). detail is the kick reason or the
        /// no_match explanation, else null.</summary>
        public Action OnClosed(Action<string, string> listener)
        {
            return AddListener(closedListeners, listener);
        }

        private Action AddListener<T>(List<T> list, T listener) where T : class
        {
            if (listener == null) throw new ArgumentNullException("listener");
            lock (stateLock) list.Add(listener);
            return () => { lock (stateLock) list.Remove(listener); };
        }

        private List<T> Snapshot<T>(List<T> list)
        {
            lock (stateLock) return new List<T>(list);
        }

        private void Call(Action action)
        {
            try { action(); }
            catch (Exception error) { owner.ReportListenerError(error); }
        }
        #endregion

        #region sending and leaving
        /// <summary>Sends a message to the room code's message(room, player, type, data).
        /// While the connection is down (between OnReconnecting and OnReconnected) messages are not sent.
        /// Limits: 4 KB per message, 60 messages a second.</summary>
        public void Send(string type, object data = null)
        {
            if (string.IsNullOrEmpty(type))
            {
                throw new ArgumentException("room.Send: the message type must be a non-empty string, for example room.Send(\"move\", new Dictionary<string, object> { { \"x\", 1 } }).");
            }
            if (bridgeRoomId >= 0)
            {
                if (!closed && !reconnecting) owner.BridgeRoomSend(bridgeRoomId, type, data);
                return;
            }
            var frame = GameFuseColyseusProtocol.EncodeRoomData("m", new List<object> { type, data });
            var connection = inner;
            if (!closed && !reconnecting && connection != null) connection.Send(frame);
        }

        /// <summary>Leaves on purpose. The room code hears playerLeft(..., 'quit') at once; you get OnClosed("left").</summary>
        public void Leave()
        {
            if (closed) return;
            if (bridgeRoomId >= 0) { owner.BridgeRoomLeave(bridgeRoomId); return; } // the bridge reports "closed" ("left")
            if (reconnecting) Close("left"); // nothing to tell the server over; it will time the seat out
            else if (inner != null) inner.Leave();
        }

        /// <summary>For tests: drops the socket as a lost connection would (no goodbye).</summary>
        internal void DropConnection()
        {
            var connection = inner;
            if (connection != null) connection.Abort();
        }

        /// <summary>For tests: the game is gone. Drops the socket with no goodbye and does not come back.</summary>
        internal void Abandon()
        {
            lock (stateLock) closed = true;
            reconnecting = false;
            var connection = inner;
            if (connection != null) connection.Abort();
        }
        #endregion

        #region connection events (from the socket's thread)
        void IGameFuseConnectionListener.ConnectionJoined(GameFuseColyseusConnection connection)
        {
            if (closed)
            {
                connection.Leave(); // a reconnect that finished after we gave up
                return;
            }
            inner = connection;
        }

        void IGameFuseConnectionListener.ConnectionData(GameFuseColyseusConnection connection, object type, object payload)
        {
            if (connection != inner || closed) return;
            switch (type as string)
            {
                case "hello":
                {
                    var hello = payload as IDictionary<string, object>;
                    if (hello == null) return;
                    object me, code, seconds;
                    if (hello.TryGetValue("me", out me)) Me = GameFuseRoomPlayer.From(me);
                    if (hello.TryGetValue("code", out code)) Code = code as string;
                    ReconnectSeconds = hello.TryGetValue("reconnectSeconds", out seconds) ? (int)GameFuseRoomPlayer.ToLong(seconds) : 0;
                    // What Resume() needs after a restart. The token changes on every (re)connect.
                    owner.SaveSession(hostUrl, connection.ReconnectionToken);
                    ready.TrySetResult(true);
                    if (reconnecting)
                    {
                        reconnecting = false;
                        owner.Post(() => { foreach (var l in Snapshot(reconnectedListeners)) Call(l); });
                    }
                    return;
                }
                case "players":
                {
                    var list = new List<GameFuseRoomPlayer>();
                    var items = payload as IList<object>;
                    if (items != null)
                    {
                        foreach (var item in items)
                        {
                            var player = GameFuseRoomPlayer.From(item);
                            if (player != null) list.Add(player);
                        }
                    }
                    var players = list.AsReadOnly();
                    owner.Post(() =>
                    {
                        Players = players;
                        foreach (var l in Snapshot(playersListeners)) Call(() => l(players));
                    });
                    return;
                }
                case "m":
                {
                    var pair = payload as IList<object>;
                    if (pair == null || pair.Count == 0) return;
                    var messageType = Convert.ToString(pair[0], System.Globalization.CultureInfo.InvariantCulture);
                    var data = pair.Count > 1 ? pair[1] : null;
                    owner.Post(() => DeliverMessage(messageType, data));
                    return;
                }
                case "bye":
                {
                    var bye = payload as IDictionary<string, object>;
                    object detail;
                    if (bye != null && bye.TryGetValue("detail", out detail)) closeDetail = detail as string;
                    // The server says why just before it closes the socket. A proxy in front of it (on
                    // gamefuse.co) drops the close code, so this is the only place the reason arrives.
                    object said;
                    if (bye != null && bye.TryGetValue("reason", out said))
                    {
                        var text = said as string;
                        if (text == "ended" || text == "kicked" || text == "error" || text == "no_match") byeReason = text;
                    }
                    return;
                }
            }
        }

        private void DeliverMessage(string type, object data)
        {
            List<Action<string, object>> listeners;
            lock (stateLock)
            {
                if (messageListeners.Count == 0)
                {
                    if (unheardMessages.Count < BufferedMessagesMax) unheardMessages.Add(new KeyValuePair<string, object>(type, data));
                    return;
                }
                listeners = new List<Action<string, object>>(messageListeners);
            }
            foreach (var l in listeners) Call(() => l(type, data));
        }

        void IGameFuseConnectionListener.ConnectionClosed(GameFuseColyseusConnection connection, int code)
        {
            if (closed || connection != inner) return;
            if (code == GameFuseColyseusProtocol.CloseLeft) { Close("left"); return; }
            var reason = GameFuseColyseusProtocol.CloseReason(code);
            if (reason != null) { Close(reason); return; }
            // The server said goodbye first, so this close is final even though its code got lost on the way.
            if (byeReason != null) { Close(byeReason); return; }
            // Anything else is a connection that dropped.
            if (!owner.AutoReconnect || ReconnectSeconds == 0) { Close("lost"); return; }
            var ignored = Reconnect();
        }
        #endregion

        #region bridge (Unity WebGL: the browser client owns the connection)
        internal void AttachBridge(int roomId, IDictionary<string, object> joined)
        {
            bridgeRoomId = roomId;
            ApplyHello(joined);
            ready.TrySetResult(true);
            GameFuseMultiplayerBridgeEvents.Track(roomId, this);
            var players = GameFuseMultiplayerBridgeEvents.Get(joined, "players");
            if (players != null) BridgeEvent("players", new Dictionary<string, object> { { "players", players } });
        }

        private void ApplyHello(IDictionary<string, object> hello)
        {
            var me = GameFuseMultiplayerBridgeEvents.Get(hello, "me");
            if (me != null) Me = GameFuseRoomPlayer.From(me);
            var code = GameFuseMultiplayerBridgeEvents.Get(hello, "code") as string;
            if (code != null) Code = code;
            var seconds = GameFuseMultiplayerBridgeEvents.Get(hello, "reconnectSeconds");
            if (seconds != null) ReconnectSeconds = (int)GameFuseRoomPlayer.ToLong(seconds);
        }

        // One event from the bridge, on the thread that called GameFuseMultiplayerBridgeEvents.Receive.
        internal void BridgeEvent(string ev, IDictionary<string, object> e)
        {
            if (closed) return;
            switch (ev)
            {
                case "message":
                {
                    var type = Convert.ToString(GameFuseMultiplayerBridgeEvents.Get(e, "type"), System.Globalization.CultureInfo.InvariantCulture);
                    var data = GameFuseMultiplayerBridgeEvents.Get(e, "data");
                    owner.Post(() => DeliverMessage(type, data));
                    return;
                }
                case "players":
                {
                    var list = new List<GameFuseRoomPlayer>();
                    var items = GameFuseMultiplayerBridgeEvents.Get(e, "players") as IList<object>;
                    if (items != null) foreach (var item in items) { var p = GameFuseRoomPlayer.From(item); if (p != null) list.Add(p); }
                    var players = list.AsReadOnly();
                    owner.Post(() =>
                    {
                        Players = players;
                        foreach (var l in Snapshot(playersListeners)) Call(() => l(players));
                    });
                    return;
                }
                case "reconnecting":
                    reconnecting = true;
                    owner.Post(() => { foreach (var l in Snapshot(reconnectingListeners)) Call(l); });
                    return;
                case "reconnected":
                    ApplyHello(e);
                    reconnecting = false;
                    owner.Post(() => { foreach (var l in Snapshot(reconnectedListeners)) Call(l); });
                    return;
                case "closed":
                    closeDetail = GameFuseMultiplayerBridgeEvents.Get(e, "detail") as string;
                    GameFuseMultiplayerBridgeEvents.Forget(bridgeRoomId);
                    Close(GameFuseMultiplayerBridgeEvents.Get(e, "reason") as string ?? "lost");
                    return;
            }
        }
        #endregion

        #region reconnecting and closing
        private async Task Reconnect()
        {
            reconnecting = true;
            owner.Post(() => { foreach (var l in Snapshot(reconnectingListeners)) Call(l); });
            var clock = Stopwatch.StartNew();
            double giveUpAt = ReconnectSeconds + ServerNoticeSeconds;
            var token = inner.ReconnectionToken;

            for (int attempt = 0; ; attempt++)
            {
                double wait = RetrySeconds[Math.Min(attempt, RetrySeconds.Length - 1)];
                if (clock.Elapsed.TotalSeconds + wait > giveUpAt) break;
                await Task.Delay(TimeSpan.FromSeconds(wait)).ConfigureAwait(false);
                if (closed) return; // Leave() was called while we waited
                try
                {
                    await owner.ReconnectInto(this, hostUrl, token).ConfigureAwait(false);
                    return; // OnReconnected fires when the server's hello arrives
                }
                catch (GameFuseMultiplayerException error)
                {
                    if (error.ServerCode == GameFuseColyseusProtocol.RoomGone) break;
                    // Otherwise: still offline, or the server has not noticed the drop yet. Try again.
                }
                catch (Exception)
                {
                    // Same: try again.
                }
            }
            if (!closed) Close("lost");
        }

        internal void Close(string reason)
        {
            lock (stateLock)
            {
                if (closed) return;
                closed = true;
            }
            reconnecting = false;
            owner.ClearSession();
            ready.TrySetException(new GameFuseMultiplayerException("The room closed (" + reason + ") before it let you in." + (closeDetail != null ? " " + closeDetail : ""), reason));
            var detail = closeDetail;
            owner.Post(() => { foreach (var l in Snapshot(closedListeners)) Call(() => l(reason, detail)); });
        }
        #endregion
    }
}
