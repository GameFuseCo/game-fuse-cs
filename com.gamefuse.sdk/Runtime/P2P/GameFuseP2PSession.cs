using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseP2PPlayer</c> is one player of a P2P session: their GameFuse
    /// user id, name, seat (0, 1, 2…), whether they are connected and the options they joined with.</summary>
    public class GameFuseP2PPlayer
    {
        public long Id { get; private set; }
        public string Name { get; private set; }
        public int Seat { get; private set; }
        /// <summary>True for the host, and for a player whose connection to the host is open.</summary>
        public bool Connected { get; private set; }
        /// <summary>What the player passed as options when joining (never null).</summary>
        public IDictionary<string, object> Options { get; private set; }

        public GameFuseP2PPlayer(long id, string name, int seat, bool connected, IDictionary<string, object> options = null)
        {
            Id = id;
            Name = name;
            Seat = seat;
            Connected = connected;
            Options = options ?? new Dictionary<string, object>();
        }

        internal static GameFuseP2PPlayer From(object value, bool? connected = null)
        {
            var map = value as IDictionary<string, object>;
            if (map == null) return null;
            object isConnected = GameFuseMultiplayerBridgeEvents.Get(map, "connected");
            return new GameFuseP2PPlayer(
                GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "id")),
                GameFuseMultiplayerBridgeEvents.Get(map, "name") as string,
                (int)GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "seat")),
                connected ?? (!(isConnected is bool) || (bool)isConnected),
                GameFuseMultiplayerBridgeEvents.Get(map, "options") as IDictionary<string, object>);
        }

        internal Dictionary<string, object> ToFrame()
        {
            return new Dictionary<string, object> { { "id", Id }, { "name", Name }, { "seat", Seat }, { "connected", Connected }, { "options", Options } };
        }

        internal bool Same(GameFuseP2PPlayer other)
        {
            return other != null && Id == other.Id && Name == other.Name && Seat == other.Seat && Connected == other.Connected
                && GameFuseMultiplayerJson.Serialize(Options) == GameFuseMultiplayerJson.Serialize(other.Options);
        }

        public override string ToString()
        {
            return "GameFuseP2PPlayer(id " + Id + ", " + Name + ", seat " + Seat + (Connected ? "" : ", not connected") + ")";
        }
    }

    /// <summary>Class <c>GameFuseP2PRound</c> is the game round GameFuse made for the session:
    /// the id of the multiplayer game round, and each player's own game round id by user id.</summary>
    public class GameFuseP2PRound
    {
        public long MultiplayerGameRoundId { get; private set; }
        public IReadOnlyDictionary<long, long> GameRoundIds { get; private set; }

        public GameFuseP2PRound(long multiplayerGameRoundId, IDictionary<long, long> gameRoundIds)
        {
            MultiplayerGameRoundId = multiplayerGameRoundId;
            GameRoundIds = new Dictionary<long, long>(gameRoundIds ?? new Dictionary<long, long>());
        }

        // Both spellings: Rails sends multiplayer_game_round_id / game_round_ids, the relay room multiplayerGameRoundId / gameRoundIds.
        internal static GameFuseP2PRound From(object value)
        {
            var map = value as IDictionary<string, object>;
            if (map == null) return null;
            var id = GameFuseMultiplayerBridgeEvents.Get(map, "multiplayer_game_round_id") ?? GameFuseMultiplayerBridgeEvents.Get(map, "multiplayerGameRoundId");
            var rounds = (GameFuseMultiplayerBridgeEvents.Get(map, "game_round_ids") ?? GameFuseMultiplayerBridgeEvents.Get(map, "gameRoundIds")) as IDictionary<string, object>;
            var ids = new Dictionary<long, long>();
            if (rounds != null) foreach (var pair in rounds) ids[GameFuseRoomPlayer.ToLong(pair.Key)] = GameFuseRoomPlayer.ToLong(pair.Value);
            return new GameFuseP2PRound(GameFuseRoomPlayer.ToLong(id), ids);
        }

        internal bool Same(GameFuseP2PRound other)
        {
            if (other == null || MultiplayerGameRoundId != other.MultiplayerGameRoundId || GameRoundIds.Count != other.GameRoundIds.Count) return false;
            foreach (var pair in GameRoundIds)
            {
                long theirs;
                if (!other.GameRoundIds.TryGetValue(pair.Key, out theirs) || theirs != pair.Value) return false;
            }
            return true;
        }
    }

    /// <summary>Class <c>GameFuseP2PResult</c> is one player's result, given to
    /// GameFuseP2PSession.End. It is saved to that player's game round.</summary>
    public class GameFuseP2PResult
    {
        public long UserId;
        public double? Score;
        public int? Place;
        public IDictionary<string, object> Metadata;

        public GameFuseP2PResult()
        {
        }

        public GameFuseP2PResult(long userId, double? score = null, int? place = null, IDictionary<string, object> metadata = null)
        {
            UserId = userId;
            Score = score;
            Place = place;
            Metadata = metadata;
        }

        internal Dictionary<string, object> ToJson(string userIdKey)
        {
            var result = new Dictionary<string, object> { { userIdKey, UserId } };
            if (Score.HasValue) result["score"] = Score.Value;
            if (Place.HasValue) result["place"] = Place.Value;
            if (Metadata != null) result["metadata"] = Metadata;
            return result;
        }
    }

    /// <summary>How a session reaches the other players. Two of them: GameFuseP2PDirectLink
    /// (WebRTC data channels) and GameFuseP2PRelayLink (through the GameFuse multiplayer server).
    /// A frame is a JSON array (P2P-CONTRACT.md section 3) as a List&lt;object&gt;.
    /// Every call is made with the session's Gate held.</summary>
    internal interface IGameFuseP2PLink
    {
        string Transport { get; }
        /// <summary>True when the host tells the clients the player list with "p" frames (direct).</summary>
        bool HostSendsPlayers { get; }
        /// <summary>From a client. Dropped when there is no open connection to the host.</summary>
        void SendToHost(List<object> frame);
        /// <summary>From the host, to one connected client.</summary>
        void SendToClient(long playerId, List<object> frame);
        /// <summary>From the host, to every connected client but exceptId (0, or the host's own id: nobody is left out).</summary>
        void SendToClients(List<object> frame, long exceptId);
        Task Lock();
        Task Kick(long playerId, string reason);
        Task End(IList<GameFuseP2PResult> results, IDictionary<string, object> metadata);
        /// <summary>The session closed: stop everything. tellGameFuse: also give the seat up.</summary>
        void Shutdown(bool tellGameFuse);
        /// <summary>For tests: stop without a word, as a game that was killed would.</summary>
        void Vanish();
        /// <summary>For tests: the connection drops (to the host, or to the multiplayer server) with no goodbye.</summary>
        void DropConnections();
    }

    /// <summary>Class <c>GameFuseP2PSession</c> is a P2P Multiplayer session you are in. Get one
    /// from GameFuseP2PMultiplayer.JoinQueue, CreateRoom or JoinRoom.
    ///
    /// One player's game is the host; the others are clients. The host holds the shared State
    /// and is the only one who changes it. The calls and events are the same whether the
    /// players are connected directly (Transport "direct") or through the GameFuse multiplayer
    /// server (Transport "relay").
    ///
    /// Events (each On… method returns an Action that removes the listener):
    ///   OnPlayers(players)             the player list changed
    ///   OnHost(host, isMe)             the host is known, or changed
    ///   OnMessage(type, data, from)    a message from a player
    ///   OnState(state, patch)          the shared state changed; patch is null for a whole new state
    ///   OnRound(round)                 GameFuse made the game round, or added a player to it
    ///   OnReconnecting()               lost the host; getting back, or changing host
    ///   OnReconnected()
    ///   OnConnectFailed(player)        host only: a player was matched but could not connect to you
    ///   OnClosed(reason, detail)       reason: "ended" | "kicked" | "left" | "lost" | "no_match"
    ///
    /// Messages, and the latest host, players, state, round and close, that arrive before a
    /// listener is added are kept for the first one. Events run where GameFuseP2PMultiplayer.DispatchEvents()
    /// is called (Unity's main thread with GameFuseP2PMultiplayerUnity.Create()).</summary>
    public class GameFuseP2PSession
    {
        /// <summary>The most one message's data, or the whole state, may be as JSON: 48 KB.</summary>
        public const int MaxMessageBytes = 48 * 1024;
        /// <summary>The most one frame between two players may be as text: 64 KB. A longer one is dropped by whoever gets it.</summary>
        internal const int MaxFrameBytes = 64 * 1024;
        private const int ResyncEveryMs = 1000;
        private const int UnheardMessagesMax = 200;

        internal readonly object Gate = new object();
        private readonly GameFuseP2PMultiplayer owner;
        private readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private IGameFuseP2PLink link;

        private GameFuseP2PPlayer me;
        private List<GameFuseP2PPlayer> players = new List<GameFuseP2PPlayer>();
        private IReadOnlyList<GameFuseP2PPlayer> playersView = new List<GameFuseP2PPlayer>().AsReadOnly();
        private long hostId;
        private bool hostKnown;
        private bool isHost;
        private Dictionary<string, object> state = new Dictionary<string, object>();
        private long version;
        private int stateBytesAtMost = 2; // the state is no more than this as JSON; -1: not known (it came from another host)
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private long resyncAskedMs = -ResyncEveryMs;
        private GameFuseP2PRound round;
        private bool reconnecting;
        private bool connected;      // a client: the way to the host is open. The host: always.
        private bool started;        // has been connected at least once
        private readonly List<List<object>> waitingFrames = new List<List<object>>(); // what a client sent before it was first connected
        private volatile bool closed;
        private readonly HashSet<long> sentState = new HashSet<long>(); // relay host: the clients that have the whole state

        private readonly List<Action<IReadOnlyList<GameFuseP2PPlayer>>> playersListeners = new List<Action<IReadOnlyList<GameFuseP2PPlayer>>>();
        private readonly List<Action<GameFuseP2PPlayer, bool>> hostListeners = new List<Action<GameFuseP2PPlayer, bool>>();
        private readonly List<Action<string, object, GameFuseP2PPlayer>> messageListeners = new List<Action<string, object, GameFuseP2PPlayer>>();
        private readonly List<Action<IDictionary<string, object>, IDictionary<string, object>>> stateListeners = new List<Action<IDictionary<string, object>, IDictionary<string, object>>>();
        private readonly List<Action<GameFuseP2PRound>> roundListeners = new List<Action<GameFuseP2PRound>>();
        private readonly List<Action> reconnectingListeners = new List<Action>();
        private readonly List<Action> reconnectedListeners = new List<Action>();
        private readonly List<Action<GameFuseP2PPlayer>> connectFailedListeners = new List<Action<GameFuseP2PPlayer>>();
        private readonly List<Action<string, string>> closedListeners = new List<Action<string, string>>();
        // What nobody heard yet, kept for the first listener.
        private readonly object listenerLock = new object();
        private readonly List<Action<Action<string, object, GameFuseP2PPlayer>>> unheardMessages = new List<Action<Action<string, object, GameFuseP2PPlayer>>>();
        private bool unheardPlayers, unheardHost, unheardState, unheardRound;
        private string[] unheardClosed; // { reason, detail }

        internal GameFuseP2PSession(GameFuseP2PMultiplayer owner, bool fromQueue)
        {
            this.owner = owner;
            FromQueue = fromQueue;
        }

        internal void Attach(IGameFuseP2PLink link, string code, GameFuseP2PPlayer me)
        {
            this.link = link;
            this.me = me;
            Code = code;
            Transport = link.Transport;
        }

        #region public state
        /// <summary>The 6-character code. Share it so friends can JoinRoom(code).</summary>
        public string Code { get; private set; }
        /// <summary>"direct" (players connected to each other) or "relay" (through the GameFuse multiplayer server).</summary>
        public string Transport { get; private set; }
        /// <summary>You: Id, Name, Seat.</summary>
        public GameFuseP2PPlayer Me { get { return me; } }
        /// <summary>The latest player list.</summary>
        public IReadOnlyList<GameFuseP2PPlayer> Players { get { lock (Gate) return playersView; } }
        /// <summary>The host player (null until it is known).</summary>
        public GameFuseP2PPlayer Host { get { lock (Gate) return hostKnown ? PlayerLocked(hostId) : null; } }
        /// <summary>True when your game is the host.</summary>
        public bool IsHost { get { return isHost; } }
        /// <summary>The shared state. Read it; only the host changes it, with SetState and UpdateState.
        /// Values are null, bool, long, double, string, List&lt;object&gt; or Dictionary&lt;string, object&gt;.</summary>
        public IDictionary<string, object> State { get { lock (Gate) return state; } }
        /// <summary>The game round GameFuse made for this session (null until two players are in).</summary>
        public GameFuseP2PRound Round { get { lock (Gate) return round; } }
        public bool IsReconnecting { get { return reconnecting; } }
        public bool IsClosed { get { return closed; } }
        #endregion

        internal bool FromQueue { get; private set; }
        /// <summary>True for a queue session nobody else has joined yet (what LeaveQueue() closes).</summary>
        internal bool IsWaiting { get { lock (Gate) return FromQueue && !closed && !SawOthers; } }
        internal bool SawOthers { get; private set; }
        internal Task Ready { get { return ready.Task; } }
        internal long HostId { get { return hostId; } }
        /// <summary>For tests: how many sync calls to GameFuse this session has made (transport "direct").</summary>
        internal int SyncCalls { get { var direct = link as GameFuseP2PDirectLink; return direct != null ? direct.SyncCalls : 0; } }

        #region listeners
        public Action OnPlayers(Action<IReadOnlyList<GameFuseP2PPlayer>> listener)
        {
            bool replay;
            lock (listenerLock) { replay = unheardPlayers; unheardPlayers = false; }
            var remove = Add(playersListeners, listener);
            if (replay) { var list = Players; Call(() => listener(list)); }
            return remove;
        }

        /// <summary>(host, isMe): when the host is first known and whenever it changes.</summary>
        public Action OnHost(Action<GameFuseP2PPlayer, bool> listener)
        {
            bool replay;
            lock (listenerLock) { replay = unheardHost; unheardHost = false; }
            var remove = Add(hostListeners, listener);
            if (replay)
            {
                GameFuseP2PPlayer host;
                bool mine;
                lock (Gate) { host = PlayerLocked(hostId); mine = isHost; }
                Call(() => listener(host, mine));
            }
            return remove;
        }

        /// <summary>(type, data, from): a message from a player. data is null, bool, long, double,
        /// string, List&lt;object&gt; or Dictionary&lt;string, object&gt;. from is the player who sent it.</summary>
        public Action OnMessage(Action<string, object, GameFuseP2PPlayer> listener)
        {
            if (listener == null) throw new ArgumentNullException("listener");
            List<Action<Action<string, object, GameFuseP2PPlayer>>> unheard;
            lock (listenerLock)
            {
                messageListeners.Add(listener);
                unheard = new List<Action<Action<string, object, GameFuseP2PPlayer>>>(unheardMessages);
                unheardMessages.Clear();
            }
            foreach (var deliver in unheard) Call(() => deliver(listener));
            return () => { lock (listenerLock) messageListeners.Remove(listener); };
        }

        /// <summary>(state, patch): after every change, on the host too. patch is what
        /// UpdateState was given, or null when the whole state is new.</summary>
        public Action OnState(Action<IDictionary<string, object>, IDictionary<string, object>> listener)
        {
            bool replay;
            lock (listenerLock) { replay = unheardState; unheardState = false; }
            var remove = Add(stateListeners, listener);
            if (replay) { var now = State; Call(() => listener(now, null)); }
            return remove;
        }

        public Action OnRound(Action<GameFuseP2PRound> listener)
        {
            bool replay;
            lock (listenerLock) { replay = unheardRound; unheardRound = false; }
            var remove = Add(roundListeners, listener);
            if (replay) { var now = Round; Call(() => listener(now)); }
            return remove;
        }

        public Action OnReconnecting(Action listener)
        {
            return Add(reconnectingListeners, listener);
        }

        public Action OnReconnected(Action listener)
        {
            return Add(reconnectedListeners, listener);
        }

        /// <summary>(player): on the host only, with Transport "direct". The player was matched and
        /// has been in the session for 20 seconds, but their connection to you never opened (a strict
        /// network or a VPN can block direct connections). Fired once for that player; again only if
        /// they connect later and then cannot once more. The player is still in Players, with
        /// Connected false: you can wait, or Kick them and play on without them.</summary>
        public Action OnConnectFailed(Action<GameFuseP2PPlayer> listener)
        {
            return Add(connectFailedListeners, listener);
        }

        /// <summary>(reason, detail). reason is "ended" (the host ended the session), "kicked",
        /// "left" (you left), "lost" (the connection could not be kept or got back) or "no_match"
        /// (nobody else joined the queue in time). detail says more, or is null.</summary>
        public Action OnClosed(Action<string, string> listener)
        {
            string[] replay;
            lock (listenerLock) { replay = unheardClosed; unheardClosed = null; }
            var remove = Add(closedListeners, listener);
            if (replay != null) Call(() => listener(replay[0], replay[1]));
            return remove;
        }

        private Action Add<T>(List<T> list, T listener) where T : class
        {
            if (listener == null) throw new ArgumentNullException("listener");
            lock (listenerLock) list.Add(listener);
            return () => { lock (listenerLock) list.Remove(listener); };
        }

        private List<T> Snapshot<T>(List<T> list)
        {
            lock (listenerLock) return new List<T>(list);
        }

        private void Call(Action action)
        {
            try { action(); }
            catch (Exception error) { owner.ReportListenerError(error); }
        }
        #endregion

        #region sending
        /// <summary>Sends a message to the host's game. On the host it is delivered to the host itself.
        /// Sent before the first connection to the host is open, it is kept and sent when it opens.
        /// While the connection to the host is down (between OnReconnecting and OnReconnected) it is not sent.
        /// data: anything that can be written as JSON, at most 48 KB.</summary>
        public void Send(string type, object data = null)
        {
            SendFrame(new List<object> { "m", type, Checked("Send", type, data) });
        }

        /// <summary>Sends a message to one player.</summary>
        public void SendTo(long playerId, string type, object data = null)
        {
            SendFrame(new List<object> { "to", playerId, type, Checked("SendTo", type, data) });
        }

        /// <summary>Sends a message to every other player.</summary>
        public void Broadcast(string type, object data = null)
        {
            SendFrame(new List<object> { "all", type, Checked("Broadcast", type, data) });
        }

        private void SendFrame(List<object> frame)
        {
            lock (Gate)
            {
                if (closed) return;
                if (isHost) HostReceives(me.Id, frame);
                else if (connected) link.SendToHost(frame);
                // Not connected yet: kept and sent when the first connection opens. Lost the host: dropped.
                else if (!started && waitingFrames.Count < UnheardMessagesMax) waitingFrames.Add(frame);
            }
        }

        private static object Checked(string call, string type, object data)
        {
            if (string.IsNullOrEmpty(type))
            {
                throw new ArgumentException("session." + call + ": the message type must be a non-empty string, for example session." + call + "(" + (call == "SendTo" ? "playerId, " : "") + "\"move\", new Dictionary<string, object> { { \"x\", 1 } }).");
            }
            string what = "session." + call + "(\"" + type + "\"): the message";
            int bytes;
            var json = Written(data, what, out bytes);
            // The whole frame is measured, not only the data: ["m",<from>,"<type>",<data>] with room to spare.
            if (bytes + Encoding.UTF8.GetByteCount(type) * 6 + 64 > MaxFrameBytes)
            {
                throw new ArgumentException(what + " type is too long: the whole message must fit in 64 KB. Use a short type name.");
            }
            // Written once: this text is what goes on the wire. It is read back only by a game that gets it here (the host's own).
            return new GameFuseMultiplayerJsonText(json);
        }

        // The value as JSON (what the other players will read), and the 48 KB check.
        private static string Written(object value, string what, out int bytes)
        {
            var json = GameFuseMultiplayerJson.Serialize(value);
            bytes = Encoding.UTF8.GetByteCount(json);
            if (bytes > MaxMessageBytes)
            {
                throw new ArgumentException(what + " is " + (bytes / 1024) + " KB as JSON. The limit is 48 KB (" + MaxMessageBytes + " bytes). Send less, or send it in parts.");
            }
            return json;
        }
        #endregion

        #region host only
        /// <summary>Host only: replaces the whole shared state. At most 48 KB as JSON.</summary>
        public void SetState(IDictionary<string, object> newState)
        {
            RequireHost("set the state");
            int bytes;
            var json = Written(newState ?? new Dictionary<string, object>(), "session.SetState: the state", out bytes);
            var value = GameFuseMultiplayerJson.Parse(json) as Dictionary<string, object>; // my own copy, as the others will read it
            lock (Gate)
            {
                if (closed) return;
                RequireHost("set the state");
                state = value;
                stateBytesAtMost = bytes;
                version++;
                link.SendToClients(new List<object> { "s", version, new GameFuseMultiplayerJsonText(json, value) }, 0);
                PostState(null);
            }
        }

        /// <summary>Host only: changes part of the shared state. patch is merged in: objects merge
        /// key by key, a null value removes that key, anything else (lists too) replaces what was there.</summary>
        public void UpdateState(IDictionary<string, object> patch)
        {
            RequireHost("change the state");
            if (patch == null) throw new ArgumentNullException("patch");
            int patchBytes;
            var json = Written(patch, "session.UpdateState: the patch", out patchBytes);
            var value = GameFuseMultiplayerJson.Parse(json) as Dictionary<string, object>;
            lock (Gate)
            {
                if (closed) return;
                RequireHost("change the state");
                var merged = GameFuseP2PMergePatch.Apply(state, value) as Dictionary<string, object>;
                // A merge adds no more than the patch's own size, so the state is written out and
                // measured only when that sum could be over the limit.
                int atMost = stateBytesAtMost < 0 ? int.MaxValue : stateBytesAtMost + patchBytes;
                if (atMost > MaxMessageBytes)
                {
                    atMost = Encoding.UTF8.GetByteCount(GameFuseMultiplayerJson.Serialize(merged));
                    if (atMost > MaxMessageBytes)
                    {
                        throw new ArgumentException("session.UpdateState: the state would be " + (atMost / 1024) + " KB as JSON. The limit is 48 KB (" + MaxMessageBytes + " bytes).");
                    }
                }
                state = merged;
                stateBytesAtMost = atMost;
                version++;
                link.SendToClients(new List<object> { "d", version, new GameFuseMultiplayerJsonText(json, value) }, 0);
                PostState(value);
            }
        }

        /// <summary>Host only: nobody else may join.</summary>
        public Task Lock()
        {
            RequireHost("lock the session");
            lock (Gate) return closed ? Task.CompletedTask : link.Lock();
        }

        /// <summary>Host only: removes a player. They get OnClosed("kicked", reason).</summary>
        public Task Kick(long playerId, string reason = null)
        {
            RequireHost("kick a player");
            if (playerId == me.Id) throw new ArgumentException("session.Kick: the host cannot kick itself. Call Leave() to leave, or End() to end the session.");
            lock (Gate) return closed ? Task.CompletedTask : link.Kick(playerId, reason);
        }

        /// <summary>Host only: ends the session for everyone (OnClosed("ended")) and saves each
        /// result to that player's game round.</summary>
        public Task End(IList<GameFuseP2PResult> results = null, IDictionary<string, object> metadata = null)
        {
            RequireHost("end the session");
            lock (Gate) return closed ? Task.CompletedTask : link.End(results, metadata);
        }

        private void RequireHost(string what)
        {
            if (!isHost) throw new GameFuseMultiplayerException("Only the host can " + what + ". Check session.IsHost first.", "not_host");
        }
        #endregion

        /// <summary>Leaves the session; you get OnClosed("left"). When the host leaves, another player becomes the host.</summary>
        public void Leave()
        {
            Close("left", null);
        }

        /// <summary>For tests: stops as a game that was killed would, without telling anyone.</summary>
        internal void Vanish()
        {
            lock (Gate)
            {
                if (closed) return;
                closed = true;
                link.Vanish();
            }
            owner.Forget(this);
        }

        /// <summary>For tests: the host's next change looks to the clients as if one before it never arrived.</summary>
        internal void MissOneChangeForTests()
        {
            lock (Gate) version++;
        }

        /// <summary>For tests: the connection drops with no goodbye; the session then gets back by itself.</summary>
        internal void DropConnections()
        {
            lock (Gate)
            {
                if (!closed) link.DropConnections();
            }
        }

        #region what the link tells the session (Gate may be held or not)
        /// <summary>The host is known, or changed.</summary>
        internal void LinkHost(long id)
        {
            lock (Gate)
            {
                if (closed || (hostKnown && id == hostId)) return;
                bool wasHost = isHost;
                bool first = !hostKnown;
                hostKnown = true;
                hostId = id;
                isHost = id == me.Id;
                sentState.Clear();
                if (isHost)
                {
                    connected = true;
                    started = true;
                    if (!first)
                    {
                        // The host changed to me: my copy of the state is now the state.
                        stateBytesAtMost = -1;
                        version++;
                        link.SendToClients(new List<object> { "s", version, state }, 0);
                        foreach (var p in players) if (p.Id != me.Id && p.Connected) sentState.Add(p.Id);
                    }
                    else
                    {
                        SendStateToNewClients();
                    }
                    FlushWaitingFrames();
                }
                else if (wasHost)
                {
                    connected = false; // no longer the host: a client again, until the link says it is connected
                }
                PostHost();
                if (isHost) ready.TrySetResult(true);
            }
        }

        /// <summary>The player list as the link knows it (the host's own list, or the relay room's).</summary>
        internal void LinkPlayers(List<GameFuseP2PPlayer> list)
        {
            lock (Gate)
            {
                if (closed) return;
                if (list.Count > 1) SawOthers = true;
                if (SamePlayers(list)) return;
                SetPlayersLocked(list);
                if (isHost && link.HostSendsPlayers) link.SendToClients(PlayersFrame(), 0);
                if (isHost) SendStateToNewClients();
            }
        }

        /// <summary>Direct, on the host: a client's channel opened. It gets the player list and the whole state.</summary>
        internal void LinkClientOpen(long playerId)
        {
            lock (Gate)
            {
                if (closed || !isHost) return;
                link.SendToClient(playerId, PlayersFrame());
                link.SendToClient(playerId, new List<object> { "s", version, state });
                if (round != null) link.SendToClient(playerId, RoundFrame());
            }
        }

        /// <summary>A client: the way to the host is open (again).</summary>
        internal void LinkUp()
        {
            lock (Gate)
            {
                if (closed) return;
                connected = true;
                started = true;
                FlushWaitingFrames();
                if (reconnecting)
                {
                    reconnecting = false;
                    owner.Post(() => { foreach (var l in Snapshot(reconnectedListeners)) Call(l); });
                }
            }
            ready.TrySetResult(true);
        }

        private void FlushWaitingFrames()
        {
            if (waitingFrames.Count == 0) return;
            var waiting = new List<List<object>>(waitingFrames);
            waitingFrames.Clear();
            foreach (var frame in waiting)
            {
                if (isHost) HostReceives(me.Id, frame);
                else link.SendToHost(frame);
            }
        }

        internal void LinkRound(GameFuseP2PRound value)
        {
            if (value == null) return;
            lock (Gate)
            {
                if (closed || value.Same(round)) return;
                round = value;
                // Direct: connected clients do not ask GameFuse any more, so the host tells them.
                if (isHost && link.HostSendsPlayers) link.SendToClients(RoundFrame(), 0);
                owner.Post(() =>
                {
                    var listeners = Snapshot(roundListeners);
                    if (listeners.Count == 0) { lock (listenerLock) unheardRound = true; return; }
                    foreach (var l in listeners) Call(() => l(value));
                });
            }
        }

        /// <summary>Lost the host (or, on relay, the multiplayer server).</summary>
        internal void LinkDown()
        {
            lock (Gate)
            {
                if (closed) return;
                if (!isHost) connected = false;
                if (reconnecting) return;
                reconnecting = true;
                owner.Post(() => { foreach (var l in Snapshot(reconnectingListeners)) Call(l); });
            }
        }

        /// <summary>Direct, on the host: a player has been in the room for 20 seconds and could not connect.</summary>
        internal void LinkConnectFailed(long playerId)
        {
            lock (Gate)
            {
                if (closed || !isHost || playerId == me.Id) return;
                var player = PlayerLocked(playerId);
                owner.Post(() => { foreach (var l in Snapshot(connectFailedListeners)) Call(() => l(player)); });
            }
        }

        internal void LinkClosed(string reason, string detail)
        {
            Close(reason, detail);
        }

        /// <summary>One frame from another player (P2P-CONTRACT.md section 3).</summary>
        internal void LinkFrame(long from, object value)
        {
            var f = value as IList<object>;
            if (f == null || f.Count == 0) return;
            var kind = f[0] as string;
            lock (Gate)
            {
                if (closed) return;
                if (isHost)
                {
                    if (from != me.Id) HostReceives(from, f);
                    return;
                }
                if (!hostKnown || from != hostId) return; // a client listens to the host only
                switch (kind)
                {
                    case "m":
                        if (f.Count >= 3) PostMessage(Text(f[2]), f.Count > 3 ? f[3] : null, GameFuseRoomPlayer.ToLong(f[1]));
                        return;
                    case "p":
                    {
                        if (!link.HostSendsPlayers || f.Count < 2) return;
                        var list = new List<GameFuseP2PPlayer>();
                        var items = f[1] as IList<object>;
                        if (items != null) foreach (var item in items) { var p = GameFuseP2PPlayer.From(item); if (p != null) list.Add(p); }
                        if (list.Count > 1) SawOthers = true;
                        if (!SamePlayers(list)) SetPlayersLocked(list);
                        return;
                    }
                    case "s":
                        if (f.Count < 3) return;
                        version = GameFuseRoomPlayer.ToLong(f[1]);
                        state = f[2] as Dictionary<string, object> ?? new Dictionary<string, object>();
                        PostState(null);
                        return;
                    case "round":
                        if (f.Count >= 2) LinkRound(GameFuseP2PRound.From(f[1]));
                        return;
                    case "d":
                    {
                        if (f.Count < 3) return;
                        if (GameFuseRoomPlayer.ToLong(f[1]) != version + 1)
                        {
                            // A change was missed: ask the host for the whole state, at most once a second.
                            long now = clock.ElapsedMilliseconds;
                            if (now - resyncAskedMs >= ResyncEveryMs)
                            {
                                resyncAskedMs = now;
                                link.SendToHost(new List<object> { "resync" });
                            }
                            return;
                        }
                        var patch = f[2] as Dictionary<string, object>;
                        state = GameFuseP2PMergePatch.Apply(state, f[2]) as Dictionary<string, object> ?? new Dictionary<string, object>();
                        version++;
                        PostState(patch);
                        return;
                    }
                    case "bye":
                    {
                        var reason = f.Count > 1 ? f[1] as string : null;
                        var detail = f.Count > 2 ? f[2] as string : null;
                        if (reason == "ended" || reason == "kicked") Close(reason, string.IsNullOrEmpty(detail) ? null : detail);
                        return;
                    }
                }
            }
        }
        #endregion

        #region inside
        // The host's side of a frame from a client, or from the host's own game.
        private void HostReceives(long from, IList<object> f)
        {
            var kind = f[0] as string;
            if (kind == "m" && f.Count >= 2)
            {
                PostMessage(Text(f[1]), f.Count > 2 ? f[2] : null, from);
            }
            else if (kind == "resync")
            {
                if (from != me.Id) link.SendToClient(from, new List<object> { "s", version, state });
            }
            else if (kind == "to" && f.Count >= 3)
            {
                long target = GameFuseRoomPlayer.ToLong(f[1]);
                var type = Text(f[2]);
                var data = f.Count > 3 ? f[3] : null;
                if (target == me.Id) PostMessage(type, data, from);
                else if (target != from) link.SendToClient(target, new List<object> { "m", from, type, data });
            }
            else if (kind == "all" && f.Count >= 2)
            {
                var type = Text(f[1]);
                var data = f.Count > 2 ? f[2] : null;
                link.SendToClients(new List<object> { "m", from, type, data }, from);
                if (from != me.Id) PostMessage(type, data, from);
            }
        }

        private static string Text(object value)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private GameFuseP2PPlayer PlayerLocked(long id)
        {
            foreach (var p in players) if (p.Id == id) return p;
            if (me != null && id == me.Id) return me;
            return new GameFuseP2PPlayer(id, null, -1, false);
        }

        private bool SamePlayers(List<GameFuseP2PPlayer> list)
        {
            if (list.Count != players.Count) return false;
            for (int i = 0; i < list.Count; i++) if (!list[i].Same(players[i])) return false;
            return true;
        }

        private void SetPlayersLocked(List<GameFuseP2PPlayer> list)
        {
            players = list;
            var view = list.AsReadOnly();
            playersView = view;
            owner.Post(() =>
            {
                var listeners = Snapshot(playersListeners);
                if (listeners.Count == 0) { lock (listenerLock) unheardPlayers = true; return; }
                foreach (var l in listeners) Call(() => l(view));
            });
        }

        private List<object> RoundFrame()
        {
            var ids = new Dictionary<string, object>();
            foreach (var pair in round.GameRoundIds) ids[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value;
            return new List<object> { "round", new Dictionary<string, object> { { "multiplayer_game_round_id", round.MultiplayerGameRoundId }, { "game_round_ids", ids } } };
        }

        private List<object> PlayersFrame()
        {
            var list = new List<object>();
            foreach (var p in players) list.Add(p.ToFrame());
            return new List<object> { "p", list };
        }

        // Relay, on the host: a player who is new, or back, gets the whole state.
        private void SendStateToNewClients()
        {
            if (link.HostSendsPlayers) return; // direct: LinkClientOpen does it
            var connected = new HashSet<long>();
            foreach (var p in players)
            {
                if (p.Id == me.Id || !p.Connected) continue;
                connected.Add(p.Id);
                if (sentState.Add(p.Id)) link.SendToClient(p.Id, new List<object> { "s", version, state });
            }
            sentState.IntersectWith(connected);
        }

        private void PostHost()
        {
            long id = hostId;
            bool mine = isHost;
            owner.Post(() =>
            {
                var listeners = Snapshot(hostListeners);
                if (listeners.Count == 0) { lock (listenerLock) unheardHost = true; return; }
                GameFuseP2PPlayer host;
                lock (Gate) host = PlayerLocked(id);
                foreach (var l in listeners) Call(() => l(host, mine));
            });
        }

        private void PostState(IDictionary<string, object> patch)
        {
            var now = state;
            owner.Post(() =>
            {
                var listeners = Snapshot(stateListeners);
                if (listeners.Count == 0) { lock (listenerLock) unheardState = true; return; }
                foreach (var l in listeners) Call(() => l(now, patch));
            });
        }

        private void PostMessage(string type, object data, long fromId)
        {
            var from = PlayerLocked(fromId);
            try { data = GameFuseMultiplayerJsonText.Plain(data); } // my own message, read back as the others would read it
            catch (FormatException) { return; }
            owner.Post(() =>
            {
                List<Action<string, object, GameFuseP2PPlayer>> listeners;
                lock (listenerLock)
                {
                    if (messageListeners.Count == 0)
                    {
                        if (unheardMessages.Count < UnheardMessagesMax) unheardMessages.Add(l => l(type, data, from));
                        return;
                    }
                    listeners = new List<Action<string, object, GameFuseP2PPlayer>>(messageListeners);
                }
                foreach (var l in listeners) Call(() => l(type, data, from));
            });
        }

        internal void Close(string reason, string detail)
        {
            lock (Gate)
            {
                if (closed) return;
                closed = true;
                reconnecting = false;
                connected = false;
                waitingFrames.Clear();
                if (link != null) link.Shutdown(reason == "left" || reason == "lost" || reason == "no_match");
                owner.Post(() =>
                {
                    var listeners = Snapshot(closedListeners);
                    if (listeners.Count == 0) { lock (listenerLock) unheardClosed = new[] { reason, detail }; return; }
                    foreach (var l in listeners) Call(() => l(reason, detail));
                });
            }
            owner.Forget(this);
            ready.TrySetException(new GameFuseMultiplayerException(detail ?? "The session closed (" + reason + ") before you were in.", reason == "kicked" && detail == "full" ? "full" : reason));
        }
        #endregion
    }

    /// <summary>JSON merge patch (RFC 7396) on the multiplayer JSON values: objects merge key by
    /// key, null removes a key, anything else (lists too) replaces. The target is not changed;
    /// the parts the patch does not touch are shared with the result.</summary>
    public static class GameFuseP2PMergePatch
    {
        public static object Apply(object target, object patch)
        {
            var changes = patch as IDictionary<string, object>;
            if (changes == null) return patch;
            var from = target as IDictionary<string, object>;
            var result = from != null ? new Dictionary<string, object>(from) : new Dictionary<string, object>();
            foreach (var change in changes)
            {
                if (change.Value == null)
                {
                    result.Remove(change.Key);
                }
                else
                {
                    object old;
                    result.TryGetValue(change.Key, out old);
                    result[change.Key] = Apply(old, change.Value);
                }
            }
            return result;
        }
    }
}
