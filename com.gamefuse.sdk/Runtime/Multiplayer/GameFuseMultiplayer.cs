using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Thrown when signing in, joining or resuming fails. Code is set for the
    /// failures a game may want to handle: "no_match" (nobody else came within the room
    /// code's matchmaking.waitSeconds), "rejected" (the room code's findRoom turned you
    /// away), "cancelled" (LeaveQueue() was called) and "busy" (the game is at its usage
    /// limit and no new room could be opened). Status is the HTTP status, when there was one.</summary>
    public class GameFuseMultiplayerException : Exception
    {
        public string Code { get; private set; }
        public int Status { get; internal set; }
        /// <summary>Colyseus's own error number (4212 = the room no longer exists).</summary>
        internal int ServerCode { get; set; }

        public GameFuseMultiplayerException(string message, string code = null) : base(message)
        {
            Code = code;
        }

        public GameFuseMultiplayerException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    /// <summary>Where the multiplayer client keeps the saved guest token
    /// (gamefuse.guest.&lt;gameId&gt;) and what Resume() needs (gamefuse.room.&lt;gameId&gt;).
    /// Reads happen on the thread that calls SignInAsGuest/Resume; writes happen where events
    /// are dispatched, so a Unity PlayerPrefs storage is only touched on the main thread.</summary>
    public interface IGameFuseMultiplayerStorage
    {
        string GetItem(string key);
        void SetItem(string key, string value);
        void RemoveItem(string key);
    }

    /// <summary>Keeps items in memory only (the default outside Unity).</summary>
    public class GameFuseMemoryStorage : IGameFuseMultiplayerStorage
    {
        private readonly Dictionary<string, string> items = new Dictionary<string, string>();

        public string GetItem(string key)
        {
            lock (items)
            {
                string value;
                return items.TryGetValue(key, out value) ? value : null;
            }
        }

        public void SetItem(string key, string value)
        {
            lock (items) items[key] = value;
        }

        public void RemoveItem(string key)
        {
            lock (items) items.Remove(key);
        }
    }

    /// <summary>Settings for a GameFuseMultiplayer.</summary>
    public class GameFuseMultiplayerOptions
    {
        /// <summary>The game's id and token from the GameFuse dashboard (GameFuseSettings.GameId and GameApiKey).</summary>
        public string GameId;
        public string GameToken;
        /// <summary>Only for pointing at another GameFuse, e.g. http://localhost:3000.</summary>
        public string ApiUrl = GameFuseMultiplayer.DefaultApiUrl;
        /// <summary>Set false to get OnClosed("lost") at once when the connection drops.</summary>
        public bool AutoReconnect = true;
        /// <summary>Where the guest token and resume data are kept. Default: in memory.</summary>
        public IGameFuseMultiplayerStorage Storage;
        /// <summary>False (default): events wait in a queue until DispatchEvents() is called, so they
        /// run on your thread (Unity's main thread). True: events run at once on a background thread.</summary>
        public bool DispatchImmediately = false;
        /// <summary>Called when one of your event listeners throws. Default: written to Console.Error.</summary>
        public Action<Exception> OnListenerError;
        /// <summary>Optional HTTP handler (for proxies or tests).</summary>
        public HttpMessageHandler HttpHandler;
        /// <summary>Do the networking through this instead of ClientWebSocket and HttpClient.
        /// GameFuseMultiplayerUnity.Create() sets it on WebGL builds; leave it null elsewhere.</summary>
        public IGameFuseMultiplayerBridge Bridge;
    }

    /// <summary>Class <c>GameFuseMultiplayer</c> is the realtime multiplayer client.
    /// Sign in (as a guest, or with a signed-in GameFuse user's token), then join a queue,
    /// create a private room or join one by its code. Plain C# with no UnityEngine
    /// dependency; in Unity use GameFuseMultiplayerUnity.Create() which wires it to GameFuse,
    /// PlayerPrefs and the main thread.
    /// </summary>
    public class GameFuseMultiplayer
    {
        public const string DefaultApiUrl = "https://gamefuse.co";
        private const int HelloTimeoutMs = 10000;
        private const int RequestTimeoutMs = 30000;
        private static readonly int[] ResumeWaitsMs = { 0, 500, 1000 };

        #region instance vars
        private readonly string apiUrl;
        private readonly string gameId;
        private readonly string gameToken;
        private readonly IGameFuseMultiplayerStorage storage;
        private readonly HttpClient http;
        private readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        private readonly Action<Exception> onListenerError;
        private CancellationTokenSource waiting;
        private readonly IGameFuseMultiplayerBridge bridge;
        private readonly int bridgeId;
        #endregion

        #region public state
        public bool AutoReconnect { get; private set; }
        public bool DispatchImmediately { get; private set; }
        /// <summary>The player's GameFuse authentication token (null until signed in).</summary>
        public string Token { get; private set; }
        public bool IsGuest { get; private set; }
        public bool IsSignedIn { get { return !string.IsNullOrEmpty(Token); } }
        public string ApiUrl { get { return apiUrl; } }
        public string GameId { get { return gameId; } }
        #endregion

        public GameFuseMultiplayer(string gameId, string gameToken, string apiUrl = null)
            : this(new GameFuseMultiplayerOptions { GameId = gameId, GameToken = gameToken, ApiUrl = apiUrl ?? DefaultApiUrl })
        {
        }

        public GameFuseMultiplayer(GameFuseMultiplayerOptions options)
        {
            if (options == null || string.IsNullOrEmpty(options.GameId))
            {
                throw new ArgumentException("GameFuseMultiplayer needs a GameId and GameToken, for example new GameFuseMultiplayer(\"12\", \"...\"). Both are on the game's page on the GameFuse dashboard.");
            }
            apiUrl = (string.IsNullOrEmpty(options.ApiUrl) ? DefaultApiUrl : options.ApiUrl).TrimEnd('/');
            gameId = options.GameId;
            gameToken = options.GameToken;
            AutoReconnect = options.AutoReconnect;
            DispatchImmediately = options.DispatchImmediately;
            storage = options.Storage ?? new GameFuseMemoryStorage();
            onListenerError = options.OnListenerError ?? (error => Console.Error.WriteLine("GameFuse multiplayer: an event listener threw: " + error));
            bridge = options.Bridge;
            if (bridge != null)
            {
                // No HttpClient: the bridge does the networking (WebGL has neither threads nor HttpClient).
                bridgeId = GameFuseMultiplayerBridgeEvents.NextId();
                bridge.Create(bridgeId, GameFuseMultiplayerJson.Serialize(new Dictionary<string, object>
                {
                    { "apiUrl", apiUrl }, { "gameId", GameIdForJson() }, { "gameToken", gameToken }, { "autoReconnect", AutoReconnect },
                }));
                return;
            }
            http = options.HttpHandler != null ? new HttpClient(options.HttpHandler, false) : new HttpClient();
            http.Timeout = Timeout.InfiniteTimeSpan; // matchmaking can wait longer than HttpClient's default; each call has its own limit
            // gamefuse.co answers 403 to a request with no User-Agent, and HttpClient sends none of its own.
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "GameFuse-Unity-Multiplayer");
        }

        /// <summary>True when the networking goes through an IGameFuseMultiplayerBridge (Unity WebGL).</summary>
        public bool UsesBridge { get { return bridge != null; } }

        #region bridge
        private Task<object> BridgeCall(string method, params object[] args)
        {
            int callId = GameFuseMultiplayerBridgeEvents.NextId();
            var answer = GameFuseMultiplayerBridgeEvents.Expect(callId);
            bridge.Call(bridgeId, callId, method, GameFuseMultiplayerJson.Serialize(new List<object>(args)));
            return answer;
        }

        private async Task<GameFuseRoom> BridgeJoin(string method, params object[] args)
        {
            var value = await BridgeCall(method, args) as IDictionary<string, object>;
            if (value == null) return null; // resume: nothing to go back to
            var room = new GameFuseRoom(this, null);
            room.AttachBridge((int)GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(value, "room")), value);
            return room;
        }

        internal void BridgeRoomSend(int roomId, string type, object data)
        {
            bridge.RoomSend(roomId, type, GameFuseMultiplayerJson.Serialize(data));
        }

        internal void BridgeRoomLeave(int roomId)
        {
            bridge.RoomLeave(roomId);
        }
        #endregion

        private string GuestKey { get { return "gamefuse.guest." + gameId; } }
        private string SessionKey { get { return "gamefuse.room." + gameId; } }

        #region signing in
        /// <summary>Plays as a guest. The first call makes a guest player; later calls (and later
        /// runs, with a saved storage such as PlayerPrefs) reuse it, so a guest keeps their scores.</summary>
        public async Task SignInAsGuest()
        {
            if (bridge != null)
            {
                var signedIn = await BridgeCall("signInAsGuest") as IDictionary<string, object>;
                Token = GameFuseMultiplayerBridgeEvents.Get(signedIn, "token") as string;
                IsGuest = true;
                return;
            }
            IsGuest = true;
            Token = storage.GetItem(GuestKey);
            if (!string.IsNullOrEmpty(Token)) return;
            await MakeGuest().ConfigureAwait(false);
        }

        /// <summary>Plays as a signed-in player: pass the authentication token GameFuse gave them.</summary>
        public void UseToken(string authenticationToken)
        {
            IsGuest = false;
            Token = authenticationToken;
            if (bridge != null) BridgeCall("useToken", authenticationToken);
        }

        private async Task MakeGuest()
        {
            var body = new Dictionary<string, object> { { "game_id", GameIdForJson() }, { "game_token", gameToken } };
            var guest = await Request(apiUrl + "/api/v3/users/guest", body, null, CancellationToken.None, RequestTimeoutMs).ConfigureAwait(false);
            if (!guest.Ok)
            {
                throw new GameFuseMultiplayerException(ErrorText(guest.Body) ?? "GameFuse could not make a guest player (" + guest.Status + "). Check the game id and token.") { Status = guest.Status };
            }
            object token;
            guest.Body.TryGetValue("authentication_token", out token);
            Token = token as string;
            IsGuest = true;
            var saved = Token;
            Post(() => storage.SetItem(GuestKey, saved));
        }

        private object GameIdForJson()
        {
            long number;
            return long.TryParse(gameId, out number) ? (object)number : gameId;
        }
        #endregion

        #region joining
        /// <summary>Waits in a queue room until enough players arrive. The queue name is the game mode:
        /// JoinQueue("superpong") runs the room code uploaded with --game-mode superpong (or the "default"
        /// mode's, if superpong has none). Returns as soon as you are in the room; the room code's start()
        /// says when the game begins. If the room code has findRoom, you wait outside any room until it
        /// places you. Throws GameFuseMultiplayerException with Code "no_match", "rejected", "cancelled" or "busy".
        /// Pass options["clientVersion"] to keep players on different builds apart.</summary>
        public Task<GameFuseRoom> JoinQueue(string queue, IDictionary<string, object> options = null)
        {
            if (bridge != null) return BridgeJoin("joinQueue", queue, options ?? new Dictionary<string, object>());
            return Join(new Dictionary<string, object> { { "mode", "queue" }, { "queue", queue } }, options);
        }

        /// <summary>Stops waiting in a queue: a JoinQueue still waiting to be placed throws with Code "cancelled".</summary>
        public void LeaveQueue()
        {
            if (bridge != null) { BridgeCall("leaveQueue"); return; }
            var current = waiting;
            if (current != null)
            {
                try { current.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        /// <summary>Opens a private room; share room.Code so friends can JoinRoom(code).
        /// CreateRoom("superpong", options) runs that game mode's room code; CreateRoom() runs the "default" mode's.</summary>
        public Task<GameFuseRoom> CreateRoom(string gameMode = null, IDictionary<string, object> options = null)
        {
            if (bridge != null) return BridgeJoin("createRoom", gameMode, options ?? new Dictionary<string, object>());
            var request = new Dictionary<string, object> { { "mode", "create" } };
            if (gameMode != null) request["gameMode"] = gameMode;
            return Join(request, options);
        }

        public Task<GameFuseRoom> CreateRoom(IDictionary<string, object> options)
        {
            return CreateRoom(null, options);
        }

        /// <summary>Joins a private room by its 6-character code.</summary>
        public Task<GameFuseRoom> JoinRoom(string code, IDictionary<string, object> options = null)
        {
            if (bridge != null) return BridgeJoin("joinRoom", code, options ?? new Dictionary<string, object>());
            return Join(new Dictionary<string, object> { { "mode", "code" }, { "code", code } }, options);
        }

        /// <summary>After the game restarts: gets back into the room it was in, if the seat is still
        /// held. Returns the room, or null if there is nothing to go back to.</summary>
        public async Task<GameFuseRoom> Resume()
        {
            if (bridge != null) return await BridgeJoin("resume");
            string hostUrl, token;
            if (!ReadSession(out hostUrl, out token)) return null;
            foreach (var wait in ResumeWaitsMs)
            {
                if (wait > 0) await Task.Delay(wait).ConfigureAwait(false);
                var room = new GameFuseRoom(this, hostUrl);
                try
                {
                    await ReconnectInto(room, hostUrl, token).ConfigureAwait(false);
                    await WaitForHello(room).ConfigureAwait(false);
                    return room;
                }
                catch (GameFuseMultiplayerException error)
                {
                    if (error.ServerCode == GameFuseColyseusProtocol.RoomGone) break;
                }
                catch (Exception)
                {
                    // try again
                }
            }
            Post(() => storage.RemoveItem(SessionKey));
            return null;
        }

        private async Task<GameFuseRoom> Join(Dictionary<string, object> request, IDictionary<string, object> options)
        {
            var joinOptions = options != null ? new Dictionary<string, object>(options) : new Dictionary<string, object>();
            var ticket = await Ticket().ConfigureAwait(false);
            string hostUrl = ticket.Value;

            var body = new Dictionary<string, object>(request);
            body["ticket"] = ticket.Key;
            object clientVersion;
            if (joinOptions.TryGetValue("clientVersion", out clientVersion)) body["clientVersion"] = clientVersion;
            body["options"] = joinOptions;

            var cancel = new CancellationTokenSource();
            waiting = cancel;
            Answer joined;
            try
            {
                joined = await Request(HttpUrl(hostUrl) + "/join", body, null, cancel.Token, 0).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw new GameFuseMultiplayerException("You left the queue.", "cancelled");
            }
            finally
            {
                if (waiting == cancel) waiting = null;
                cancel.Dispose();
            }
            if (!joined.Ok)
            {
                object reason;
                joined.Body.TryGetValue("reason", out reason);
                throw new GameFuseMultiplayerException(ErrorText(joined.Body) ?? "The multiplayer server refused the join.", reason as string) { Status = joined.Status };
            }
            object reservationValue;
            joined.Body.TryGetValue("reservation", out reservationValue);
            var reservation = reservationValue as IDictionary<string, object>;
            if (reservation == null) throw new GameFuseMultiplayerException("The multiplayer server's answer had no seat reservation.");

            var room = new GameFuseRoom(this, hostUrl);
            var connection = new GameFuseColyseusConnection(room);
            object reservedToken;
            reservation.TryGetValue("reconnectionToken", out reservedToken);
            await connection.ConnectAsync(hostUrl, reservation, reservedToken as string).ConfigureAwait(false);
            await WaitForHello(room).ConfigureAwait(false);
            return room;
        }

        // Waits for the room's first 'hello'; leaves if it does not come.
        private async Task WaitForHello(GameFuseRoom room)
        {
            var finished = await Task.WhenAny(room.Ready, Task.Delay(HelloTimeoutMs)).ConfigureAwait(false);
            if (finished != room.Ready)
            {
                room.Leave();
                throw new GameFuseMultiplayerException("Connected to the room, but it did not answer. Try joining again.");
            }
            await room.Ready.ConfigureAwait(false);
        }

        /// <summary>Gets a seat back with a reconnection token (roomId:token) and connects a new socket for the room.</summary>
        internal async Task ReconnectInto(GameFuseRoom room, string hostUrl, string reconnectionToken)
        {
            int colon = reconnectionToken == null ? -1 : reconnectionToken.IndexOf(':');
            if (colon <= 0) throw new GameFuseMultiplayerException("Invalid reconnection token.");
            var roomId = reconnectionToken.Substring(0, colon);
            var token = reconnectionToken.Substring(colon + 1);
            var answer = await Request(HttpUrl(hostUrl) + "/matchmake/reconnect/" + Uri.EscapeDataString(roomId),
                new Dictionary<string, object> { { "reconnectionToken", token } }, null, CancellationToken.None, RequestTimeoutMs).ConfigureAwait(false);
            object error, code;
            if (!answer.Ok || answer.Body.TryGetValue("error", out error))
            {
                answer.Body.TryGetValue("code", out code);
                throw new GameFuseMultiplayerException(ErrorText(answer.Body) ?? "Could not get back into the room.")
                {
                    Status = answer.Status,
                    ServerCode = (int)GameFuseRoomPlayer.ToLong(code),
                };
            }
            var connection = new GameFuseColyseusConnection(room);
            await connection.ConnectAsync(hostUrl, answer.Body, token).ConfigureAwait(false);
        }

        // A fresh join ticket from GameFuse; every join needs one. Returns (ticket, host_url).
        private async Task<KeyValuePair<string, string>> Ticket()
        {
            if (!IsSignedIn)
            {
                throw new GameFuseMultiplayerException("Sign in before joining: call `await mp.SignInAsGuest()` or `mp.UseToken(authenticationToken)`.");
            }
            var url = apiUrl + "/api/v3/multiplayer/tickets";
            var answer = await Request(url, null, new Dictionary<string, string> { { "authentication-token", Token } }, CancellationToken.None, RequestTimeoutMs).ConfigureAwait(false);
            if (answer.Status == 401 && IsGuest)
            {
                // The saved guest no longer exists (the game's players were reset?). Make a new one and try once more.
                Post(() => storage.RemoveItem(GuestKey));
                await MakeGuest().ConfigureAwait(false);
                answer = await Request(url, null, new Dictionary<string, string> { { "authentication-token", Token } }, CancellationToken.None, RequestTimeoutMs).ConfigureAwait(false);
            }
            if (!answer.Ok)
            {
                throw new GameFuseMultiplayerException(ErrorText(answer.Body) ?? "GameFuse refused to give a join ticket (" + answer.Status + ").") { Status = answer.Status };
            }
            object ticket, hostUrl;
            answer.Body.TryGetValue("ticket", out ticket);
            answer.Body.TryGetValue("host_url", out hostUrl);
            if (!(ticket is string) || !(hostUrl is string)) throw new GameFuseMultiplayerException("GameFuse's join ticket answer was missing the ticket or host_url.");
            return new KeyValuePair<string, string>((string)ticket, (string)hostUrl);
        }

        private static string HttpUrl(string hostUrl)
        {
            hostUrl = hostUrl.TrimEnd('/');
            if (hostUrl.StartsWith("ws", StringComparison.OrdinalIgnoreCase)) return "http" + hostUrl.Substring(2);
            return hostUrl;
        }
        #endregion

        #region events
        /// <summary>Runs the room events that are waiting (OnMessage, OnPlayers, …) on the calling
        /// thread. Call it every frame (GameFuseMultiplayerUnity does this for you). Returns how many ran.</summary>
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
        #endregion

        #region session (for Resume)
        internal void SaveSession(string hostUrl, string token)
        {
            var text = GameFuseMultiplayerJson.Serialize(new Dictionary<string, object> { { "hostUrl", hostUrl }, { "token", token } });
            Post(() => storage.SetItem(SessionKey, text));
        }

        internal void ClearSession()
        {
            Post(() => storage.RemoveItem(SessionKey));
        }

        private bool ReadSession(out string hostUrl, out string token)
        {
            hostUrl = null;
            token = null;
            try
            {
                var saved = GameFuseMultiplayerJson.Parse(storage.GetItem(SessionKey) ?? "") as IDictionary<string, object>;
                if (saved == null) return false;
                object h, t;
                saved.TryGetValue("hostUrl", out h);
                saved.TryGetValue("token", out t);
                hostUrl = h as string;
                token = t as string;
                return !string.IsNullOrEmpty(hostUrl) && !string.IsNullOrEmpty(token);
            }
            catch (FormatException)
            {
                return false;
            }
        }
        #endregion

        #region http
        private struct Answer
        {
            public bool Ok;
            public int Status;
            public IDictionary<string, object> Body;
        }

        private static string ErrorText(IDictionary<string, object> body)
        {
            object error;
            return body.TryGetValue("error", out error) ? error as string : null;
        }

        // An answer that is not JSON. When a failed request came back with a short line of plain words
        // (GameFuse answers some refusals that way), those words become the error text, so the
        // game's developer sees the server's reason and not only a status number.
        private static IDictionary<string, object> PlainTextBody(string text, int status)
        {
            var body = new Dictionary<string, object>();
            var words = (text ?? "").Trim();
            if (status >= 400 && words.Length > 0 && words.Length <= 300 && words[0] != '<' && words[0] != '{' && words[0] != '[')
            {
                body["error"] = words + " (" + status + ")";
            }
            return body;
        }

        // POSTs JSON. Only a failure to connect (or cancel) throws. timeoutMs 0 = no limit.
        private async Task<Answer> Request(string url, object body, IDictionary<string, string> headers, CancellationToken cancel, int timeoutMs)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (var message = new HttpRequestMessage(HttpMethod.Post, url))
            {
                if (timeoutMs > 0) limit.CancelAfter(timeoutMs);
                if (body != null) message.Content = new StringContent(GameFuseMultiplayerJson.Serialize(body), Encoding.UTF8, "application/json");
                if (headers != null) foreach (var header in headers) message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                HttpResponseMessage response;
                string text;
                try
                {
                    response = await http.SendAsync(message, limit.Token).ConfigureAwait(false);
                    text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                    var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
                    throw new GameFuseMultiplayerException("Could not reach " + origin + ". Check your connection, and that the address is right.", error);
                }
                IDictionary<string, object> parsed = null;
                try { parsed = GameFuseMultiplayerJson.Parse(text) as IDictionary<string, object>; }
                catch (FormatException) { }
                var status = (int)response.StatusCode;
                response.Dispose();
                return new Answer
                {
                    Ok = status >= 200 && status < 300,
                    Status = status,
                    Body = parsed ?? PlainTextBody(text, status),
                };
            }
        }
        #endregion
    }
}
