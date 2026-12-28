using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Settings for a GameFuseP2PMultiplayer.</summary>
    public class GameFuseP2POptions
    {
        /// <summary>The game's id and token from the GameFuse dashboard (GameFuseSettings.GameId and GameApiKey).</summary>
        public string GameId;
        public string GameToken;
        /// <summary>Only for pointing at another GameFuse, e.g. http://localhost:3000.</summary>
        public string ApiUrl = GameFuseMultiplayer.DefaultApiUrl;
        /// <summary>Where the guest token is kept. Default: in memory.</summary>
        public IGameFuseMultiplayerStorage Storage;
        /// <summary>False (default): events wait in a queue until DispatchEvents() is called, so they
        /// run on your thread (Unity's main thread). True: events run at once, on whatever thread they come from.</summary>
        public bool DispatchImmediately = false;
        /// <summary>Called when one of your event listeners throws. Default: written to Console.Error.</summary>
        public Action<Exception> OnListenerError;
        /// <summary>Transport "direct": your own STUN and TURN servers. Null: the list GameFuse gives.</summary>
        public IList<GameFuseP2PIceServer> IceServers;
        /// <summary>Transport "direct": what makes the peer connections. GameFuseP2PMultiplayerUnity.Create()
        /// sets it (the com.unity.webrtc package, or the browser in WebGL builds).</summary>
        public IGameFuseP2PPeerFactory PeerFactory;
        /// <summary>How GameFuse is called. Null: HttpClient.</summary>
        public IGameFuseP2PHttp Http;
        /// <summary>How to wait a number of milliseconds. Null: Task.Delay (which never finishes in Unity WebGL builds).</summary>
        public Func<int, Task> Delay;
        /// <summary>Transport "relay" in Unity WebGL builds: the bridge of the multiplayer client it runs on.</summary>
        public IGameFuseMultiplayerBridge Bridge;
        /// <summary>Transport "direct": how long a queue session waits alone before it closes with
        /// "no_match". (With "relay" the multiplayer server does this, after 180 seconds.)</summary>
        public double QueueWaitSeconds = 180;

        // The times of P2P-CONTRACT.md section 2. Only tests change them.
        /// <summary>Milliseconds between sync calls while players are connecting (fast) and while the
        /// session still takes players (open): 0 uses what GameFuse says (1000, 2000).</summary>
        public int SyncFastMs, SyncOpenMs;
        /// <summary>No longer used: connected players do not call GameFuse at all.</summary>
        [Obsolete("No longer used: connected players do not call GameFuse.")]
        public int SyncIdleMs;
        /// <summary>How long one try to connect to the host may take.</summary>
        public double ConnectSeconds = 15;
        /// <summary>How many tries to connect to the host before the session closes with "lost".</summary>
        public int ConnectTries = 3;
        /// <summary>How long after losing the host the session keeps trying before it closes with "lost".</summary>
        public double ReconnectSeconds = 30;
    }

    /// <summary>Class <c>GameFuseP2PMultiplayer</c> is the P2P Multiplayer client. GameFuse
    /// matches the players and makes the game round; the players then send game data to each
    /// other. One player's game is the host. No room code is uploaded and no multiplayer server
    /// runs the game.
    ///
    /// Sign in (as a guest, or with a signed-in GameFuse user's token), then JoinQueue,
    /// CreateRoom or JoinRoom to get a GameFuseP2PSession. GameFuse says how the players are
    /// connected: "direct" (WebRTC data channels) when the game's Multiplayer tab is set to
    /// P2P, "relay" (through the GameFuse multiplayer server) when it is set to relay. Game
    /// code is the same for both.
    ///
    /// Plain C# with no UnityEngine dependency; in Unity use GameFuseP2PMultiplayerUnity.Create().</summary>
    public class GameFuseP2PMultiplayer
    {
        private readonly GameFuseP2POptions options;
        private readonly string apiUrl;
        private readonly string gameId;
        private readonly string gameToken;
        private readonly IGameFuseMultiplayerStorage storage;
        private readonly IGameFuseP2PHttp http;
        private readonly Action<Exception> onListenerError;
        private readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        private readonly List<GameFuseP2PSession> sessions = new List<GameFuseP2PSession>();
        private GameFuseMultiplayer relay;
        private volatile bool quitting;
        private QueueJoin queueJoin; // a JoinQueue that has not answered yet

        private sealed class QueueJoin
        {
            public volatile bool Cancelled;
        }

        #region public state
        public bool DispatchImmediately { get; private set; }
        /// <summary>The player's GameFuse authentication token (null until signed in). For a guest
        /// it is the guest player's token. Send it as the "authentication-token" header to call
        /// GameFuse's REST routes as this player, for example to read a leaderboard as a guest.</summary>
        public string Token { get; private set; }
        /// <summary>True when the player is a guest (SignInAsGuest), false after UseToken.</summary>
        public bool IsGuest { get; private set; }
        public bool IsSignedIn { get { return !string.IsNullOrEmpty(Token); } }
        public string ApiUrl { get { return apiUrl; } }
        public string GameId { get { return gameId; } }
        #endregion

        public GameFuseP2PMultiplayer(string gameId, string gameToken, string apiUrl = null)
            : this(new GameFuseP2POptions { GameId = gameId, GameToken = gameToken, ApiUrl = apiUrl ?? GameFuseMultiplayer.DefaultApiUrl })
        {
        }

        public GameFuseP2PMultiplayer(GameFuseP2POptions options)
        {
            if (options == null || string.IsNullOrEmpty(options.GameId))
            {
                throw new ArgumentException("GameFuseP2PMultiplayer needs a GameId and GameToken, for example new GameFuseP2PMultiplayer(\"12\", \"...\"). Both are on the game's page on the GameFuse dashboard.");
            }
            this.options = options;
            apiUrl = (string.IsNullOrEmpty(options.ApiUrl) ? GameFuseMultiplayer.DefaultApiUrl : options.ApiUrl).TrimEnd('/');
            gameId = options.GameId;
            gameToken = options.GameToken;
            storage = options.Storage ?? new GameFuseMemoryStorage();
            http = options.Http ?? new GameFuseP2PHttpClient();
            DispatchImmediately = options.DispatchImmediately;
            onListenerError = options.OnListenerError ?? (error => Console.Error.WriteLine("GameFuse P2P multiplayer: an event listener threw: " + error));
        }

        internal GameFuseP2POptions Options { get { return options; } }

        internal Task Delay(int milliseconds)
        {
            if (milliseconds <= 0) return Task.CompletedTask;
            return options.Delay != null ? options.Delay(milliseconds) : Task.Delay(milliseconds);
        }

        private string GuestKey { get { return "gamefuse.guest." + gameId; } }

        #region signing in
        /// <summary>Plays as a guest. The first call makes a guest player; later calls (and later
        /// runs, with a saved storage such as PlayerPrefs) reuse it, so a guest keeps their scores.</summary>
        public async Task SignInAsGuest()
        {
            IsGuest = true;
            Token = storage.GetItem(GuestKey);
            if (!string.IsNullOrEmpty(Token)) return;
            await MakeGuest();
        }

        /// <summary>Plays as a signed-in player: pass the authentication token GameFuse gave them.</summary>
        public void UseToken(string authenticationToken)
        {
            IsGuest = false;
            Token = authenticationToken;
        }

        private async Task MakeGuest()
        {
            long number;
            var body = new Dictionary<string, object> { { "game_id", long.TryParse(gameId, out number) ? (object)number : gameId }, { "game_token", gameToken } };
            var guest = await Call("POST", "/api/v3/users/guest", body, false);
            if (!guest.Ok) throw guest.Error("GameFuse could not make a guest player (" + guest.Status + "). Check the game id and token.");
            Token = GameFuseMultiplayerBridgeEvents.Get(guest.Body, "authentication_token") as string;
            IsGuest = true;
            var saved = Token;
            Post(() => storage.SetItem(GuestKey, saved));
        }
        #endregion

        #region joining
        /// <summary>Joins the oldest open session of this queue with the same clientVersion and
        /// maxPlayers, or starts one and waits in it as the host. Returns as soon as you are in the
        /// session; OnPlayers tells when the others come. A session nobody else joins closes with
        /// "no_match" after 180 seconds. maxPlayers: 2 to 16 (2 to 32 with transport "relay").
        /// Throws GameFuseMultiplayerException; its Code says why: "cancelled" after LeaveQueue(),
        /// GameFuse's reason ("not_enabled", "wrong_setup", "country_not_allowed", "plan_limit", "busy", "no_match"),
        /// or "no_direct" when the game is set to P2P and this build has no way to connect players directly.</summary>
        public Task<GameFuseP2PSession> JoinQueue(string queue, int maxPlayers = 2, string clientVersion = null, IDictionary<string, object> options = null)
        {
            if (string.IsNullOrEmpty(queue)) throw new ArgumentException("JoinQueue: the queue name must be a non-empty string, for example p2p.JoinQueue(\"1v1\").");
            CheckSize(maxPlayers);
            return JoinQueueUnlessCancelled(queue, maxPlayers, clientVersion, options);
        }

        private static GameFuseMultiplayerException Cancelled()
        {
            return new GameFuseMultiplayerException("You left the queue.", "cancelled");
        }

        private async Task<GameFuseP2PSession> JoinQueueUnlessCancelled(string queue, int maxPlayers, string clientVersion, IDictionary<string, object> options)
        {
            var joining = new QueueJoin();
            queueJoin = joining;
            try
            {
                var session = await Join("queue", queue, null, maxPlayers, clientVersion, options, joining);
                if (joining.Cancelled)
                {
                    session.Leave();
                    throw Cancelled();
                }
                return session;
            }
            catch (Exception error)
            {
                var known = error as GameFuseMultiplayerException;
                if (joining.Cancelled && (known == null || known.Code != "cancelled")) throw Cancelled();
                throw;
            }
            finally
            {
                if (queueJoin == joining) queueJoin = null;
            }
        }

        /// <summary>Opens a private session; share session.Code so friends can JoinRoom(code).</summary>
        public Task<GameFuseP2PSession> CreateRoom(int maxPlayers = 2, IDictionary<string, object> options = null)
        {
            CheckSize(maxPlayers);
            return Join("create", null, null, maxPlayers, null, options, null);
        }

        private static void CheckSize(int maxPlayers)
        {
            if (maxPlayers < 2) throw new ArgumentException("maxPlayers must be a whole number from 2 to 16 (2 to 32 when the game is set to relay).");
        }

        /// <summary>Joins a private session by its 6-character code.</summary>
        public Task<GameFuseP2PSession> JoinRoom(string code, IDictionary<string, object> options = null)
        {
            if (string.IsNullOrEmpty(code)) throw new ArgumentException("JoinRoom: pass the 6-character code of the session, for example p2p.JoinRoom(\"K7M2QX\").");
            return Join("code", null, code, 2, null, options, null);
        }

        /// <summary>Stops waiting in a queue: a JoinQueue that has not answered yet throws with Code
        /// "cancelled", and a queue session nobody else has joined yet closes with "left".</summary>
        public void LeaveQueue()
        {
            var joining = queueJoin;
            if (joining != null) joining.Cancelled = true;
            List<GameFuseP2PSession> waiting;
            lock (sessions) waiting = new List<GameFuseP2PSession>(sessions);
            foreach (var session in waiting) if (session.IsWaiting) session.Leave();
            var inner = relay;
            if (inner != null) inner.LeaveQueue();
        }

        private async Task<GameFuseP2PSession> Join(string how, string queue, string code, int maxPlayers, string clientVersion, IDictionary<string, object> joinOptions, QueueJoin joining)
        {
            if (!IsSignedIn)
            {
                throw new GameFuseMultiplayerException("Sign in before joining: call `await p2p.SignInAsGuest()` or `p2p.UseToken(authenticationToken)`.");
            }
            var settings = await Config();
            if (joining != null && joining.Cancelled) throw Cancelled();
            var transport = GameFuseMultiplayerBridgeEvents.Get(settings, "transport") as string;
            if (transport == "relay" || transport == "direct")
            {
                long most = transport == "relay" ? 32 : GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(settings, "max_players"));
                if (most <= 0) most = 16;
                if (how != "code" && maxPlayers > most) throw new ArgumentException("maxPlayers must be a whole number from 2 to " + most + ".");
            }
            if (transport == "relay") return await JoinRelay(how, queue, code, maxPlayers, clientVersion, joinOptions);
            if (transport != "direct")
            {
                bool enabled = GameFuseMultiplayerBridgeEvents.Get(settings, "enabled") is bool on && on;
                throw enabled
                    ? new GameFuseMultiplayerException("This game is set up for room code on servers, not for P2P Multiplayer. Use GameFuseMultiplayer, or choose P2P or relay on the game's Multiplayer tab.", "wrong_setup")
                    : new GameFuseMultiplayerException("Multiplayer is not switched on for this game. Switch it on on the game's Multiplayer tab.", "not_enabled");
            }
            if (options.PeerFactory == null)
            {
                throw new GameFuseMultiplayerException("This game connects players directly, and that needs the com.unity.webrtc package. Add it in the Package Manager (Add package by name: com.unity.webrtc), and make the client with GameFuseP2PMultiplayerUnity.Create().", "no_direct");
            }

            var body = new Dictionary<string, object> { { "options", joinOptions ?? new Dictionary<string, object>() } };
            string path;
            if (how == "queue")
            {
                path = "/api/v3/p2p/queue";
                body["queue"] = queue;
                body["max_players"] = maxPlayers;
                if (clientVersion != null) body["client_version"] = clientVersion;
            }
            else if (how == "create")
            {
                path = "/api/v3/p2p/rooms";
                body["max_players"] = maxPlayers;
            }
            else
            {
                path = "/api/v3/p2p/rooms/join";
                body["code"] = code;
            }
            var joined = await Call("POST", path, body, true);
            if (!joined.Ok) throw joined.Error("GameFuse refused the join (" + joined.Status + ").");
            var room = GameFuseMultiplayerBridgeEvents.Get(joined.Body, "room") as IDictionary<string, object>;
            if (room == null) throw new GameFuseMultiplayerException("GameFuse's answer had no room.");
            if (joining != null && joining.Cancelled)
            {
                var left = Quiet(Call("POST", "/api/v3/p2p/rooms/" + GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(room, "id")) + "/leave", new Dictionary<string, object>(), true));
                throw Cancelled();
            }

            var session = new GameFuseP2PSession(this, how == "queue");
            var link = new GameFuseP2PDirectLink(this, session, settings, room);
            lock (sessions) sessions.Add(session);
            link.Start(room); // in the session; the connection to the host opens a moment later
            return session;
        }

        private static async Task Quiet(Task task)
        {
            try { await task; } catch (Exception) { }
        }

        private async Task<GameFuseP2PSession> JoinRelay(string how, string queue, string code, int maxPlayers, string clientVersion, IDictionary<string, object> joinOptions)
        {
            if (relay == null)
            {
                relay = new GameFuseMultiplayer(new GameFuseMultiplayerOptions
                {
                    GameId = gameId, GameToken = gameToken, ApiUrl = apiUrl, Storage = storage, AutoReconnect = true,
                    DispatchImmediately = true, // the session queues the game's events itself
                    OnListenerError = onListenerError, Bridge = options.Bridge,
                });
            }
            relay.UseToken(Token);
            var roomOptions = joinOptions != null ? new Dictionary<string, object>(joinOptions) : new Dictionary<string, object>();
            GameFuseRoom room;
            if (how == "queue")
            {
                roomOptions["maxPlayers"] = maxPlayers;
                roomOptions["clientVersion"] = (clientVersion ?? "") + "#" + maxPlayers; // so only sessions of the same size match
                room = await relay.JoinQueue(queue, roomOptions);
            }
            else if (how == "create")
            {
                roomOptions["maxPlayers"] = maxPlayers;
                room = await relay.CreateRoom(roomOptions);
            }
            else
            {
                try
                {
                    room = await relay.JoinRoom(code, roomOptions);
                }
                catch (GameFuseMultiplayerException error)
                {
                    // The multiplayer server says these two in words only; give them the same Code as a direct game does.
                    string word = error.Code != null ? null
                        : error.Status == 404 ? "not_found"
                        : error.Status == 409 && error.Message.IndexOf("full", StringComparison.OrdinalIgnoreCase) >= 0 ? "full" : null;
                    if (word == null) throw;
                    throw new GameFuseMultiplayerException(error.Message, word) { Status = error.Status };
                }
            }
            var session = new GameFuseP2PSession(this, how == "queue");
            var link = new GameFuseP2PRelayLink(session, room, joinOptions);
            lock (sessions) sessions.Add(session);
            link.Start();
            var ignored = CloseIfNoHost(session);
            await session.Ready; // in: the multiplayer server said who the host is
            return session;
        }

        private async Task CloseIfNoHost(GameFuseP2PSession session)
        {
            await Delay(10000);
            if (!session.Ready.IsCompleted)
            {
                session.Close("lost", "In the room, but the multiplayer server did not say who the host is. Check that the game's Multiplayer tab is set to relay, then try again.");
            }
        }

        // What GET /api/v3/p2p/config says. Asked on every join: the developer may have changed the setup.
        private async Task<IDictionary<string, object>> Config()
        {
            var answer = await Call("GET", "/api/v3/p2p/config", null, true);
            if (answer.Status == 401 && IsGuest)
            {
                // The saved guest no longer exists (the game's players were reset?). Make a new one and try once more.
                Post(() => storage.RemoveItem(GuestKey));
                await MakeGuest();
                answer = await Call("GET", "/api/v3/p2p/config", null, true);
            }
            if (!answer.Ok) throw answer.Error("GameFuse did not give the P2P Multiplayer settings (" + answer.Status + ").");
            return answer.Body;
        }
        #endregion

        #region events
        /// <summary>Runs the session events that are waiting (OnMessage, OnPlayers, …) on the calling
        /// thread. Call it every frame (GameFuseP2PMultiplayerUnity does this for you). Returns how many ran.</summary>
        public int DispatchEvents()
        {
            int count = 0;
            Action next;
            while (events.TryDequeue(out next))
            {
                count++;
                try { next(); }
                catch (Exception error) { ReportListenerError(error); }
            }
            return count;
        }

        internal void Post(Action action)
        {
            if (DispatchImmediately)
            {
                try { action(); }
                catch (Exception error) { ReportListenerError(error); }
            }
            else
            {
                events.Enqueue(action);
            }
        }

        internal void ReportListenerError(Exception error)
        {
            try { onListenerError(error); } catch (Exception) { }
        }

        /// <summary>True once Quit() was called: the game is closing.</summary>
        internal bool Quitting { get { return quitting; } }

        /// <summary>The game is closing: leaves every session (GameFuse is told, so the other
        /// players get a new host at once) and closes the connections now.
        /// GameFuseP2PMultiplayerUnity.Create() calls it for you when the application quits.</summary>
        public void Quit()
        {
            quitting = true;
            List<GameFuseP2PSession> open;
            lock (sessions) open = new List<GameFuseP2PSession>(sessions);
            foreach (var session in open) session.Leave();
        }

        internal void Forget(GameFuseP2PSession session)
        {
            lock (sessions) sessions.Remove(session);
        }
        #endregion

        #region http
        internal struct Answer
        {
            public bool Ok;
            public int Status;
            public IDictionary<string, object> Body;

            public GameFuseMultiplayerException Error(string fallback)
            {
                // Code: the reason word GameFuse gave, or "busy" when it is taking too many calls.
                var code = GameFuseMultiplayerBridgeEvents.Get(Body, "reason") as string ?? (Status == 429 ? "busy" : null);
                return new GameFuseMultiplayerException(GameFuseMultiplayerBridgeEvents.Get(Body, "error") as string ?? fallback, code) { Status = Status };
            }
        }

        // One call to GameFuse. Throws only when GameFuse could not be reached.
        internal async Task<Answer> Call(string method, string path, object body, bool signedIn)
        {
            GameFuseP2PHttpAnswer answer;
            try
            {
                var headers = signedIn ? new Dictionary<string, string> { { "authentication-token", Token } } : null;
                answer = await http.Send(method, apiUrl + path, body == null ? null : GameFuseMultiplayerJson.Serialize(body), headers);
            }
            catch (Exception error)
            {
                throw new GameFuseMultiplayerException("Could not reach " + apiUrl + ". Check your connection, and that the address is right.", error);
            }
            IDictionary<string, object> parsed = null;
            try { parsed = GameFuseMultiplayerJson.Parse(answer.Text ?? "") as IDictionary<string, object>; }
            catch (FormatException) { }
            if (parsed == null)
            {
                parsed = new Dictionary<string, object>();
                var words = (answer.Text ?? "").Trim();
                if (answer.Status >= 400 && words.Length > 0 && words.Length <= 300 && words[0] != '<') parsed["error"] = words + " (" + answer.Status + ")";
            }
            return new Answer { Ok = answer.Status >= 200 && answer.Status < 300, Status = answer.Status, Body = parsed };
        }
        #endregion
    }
}
