using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Transport "direct": WebRTC data channels (P2P-CONTRACT.md sections 1 and 2).
    /// Each client has one connection, to the host. This link makes the sync call to GameFuse
    /// (it carries the offers and answers, tells who the host is and who is connected) while
    /// players are connecting, connects to the host as a client, and takes the clients'
    /// connections as the host. Once everyone is connected and the session is locked, nobody
    /// calls GameFuse until a connection drops.</summary>
    internal sealed class GameFuseP2PDirectLink : IGameFuseP2PLink
    {
        private const string CouldNotConnect = "Could not connect to the host. Some networks block direct connections.";
        private const int DisconnectedMs = 5000;   // a connection "disconnected" this long is lost
        private const int NoSyncMs = 30000;        // GameFuse not reached this long: lost
        private const int FlushMs = 500;           // a connection stays open this long after a "bye" is sent on it
        private const int ConnectFailedMs = 20000; // the host: a player in the room this long with no open connection could not connect

        private sealed class Client
        {
            public long Id;
            public IGameFuseP2PPeer Peer;
            public bool Open;
            public int Disconnects;
        }

        private readonly GameFuseP2PMultiplayer owner;
        private readonly GameFuseP2PSession session;
        private readonly object gate;
        private readonly GameFuseP2POptions options;
        private readonly IList<GameFuseP2PIceServer> iceServers;
        private readonly int fastMs, openMs;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly long roomId;
        private readonly long meId;
        private readonly string syncPath;

        private bool stopped;
        private bool first = true;
        private long hostId;
        private long epoch;
        private bool isHost;
        private string status = "open";
        private IList<object> roomPlayers = new List<object>();
        private readonly List<object> outgoing = new List<object>(); // signals for the next sync
        private TaskCompletionSource<bool> wake;
        private long lastSyncOkMs;
        private string connectedSaid; // the host: the connected list GameFuse last answered (null: none yet)
        private int syncCalls;        // for tests: how many sync calls were made

        // as a client
        private IGameFuseP2PPeer hostPeer;
        private bool hostOpen;
        private int offerNumber;
        private string offerId;     // the id of my newest offer: only its answer is taken
        private int tries;
        private int disconnects;
        private bool lost;          // between "reconnecting" and "reconnected"
        private long lostAtMs;
        private bool hostLost;      // tell GameFuse the host is gone
        private long hostLostEpoch;

        // as the host
        private readonly Dictionary<long, Client> clients = new Dictionary<long, Client>();
        private readonly Dictionary<long, long> waitingSinceMs = new Dictionary<long, long>(); // in the room and present, with no open connection: since when
        private readonly HashSet<long> connectFailedSaid = new HashSet<long>();                // the game was told; not again until they have connected

        public GameFuseP2PDirectLink(GameFuseP2PMultiplayer owner, GameFuseP2PSession session, IDictionary<string, object> config, IDictionary<string, object> room)
        {
            this.owner = owner;
            this.session = session;
            gate = session.Gate;
            options = owner.Options;
            iceServers = options.IceServers ?? IceServersFrom(GameFuseMultiplayerBridgeEvents.Get(config, "ice_servers"));
            var sync = GameFuseMultiplayerBridgeEvents.Get(config, "sync") as IDictionary<string, object>;
            fastMs = options.SyncFastMs > 0 ? options.SyncFastMs : Milliseconds(sync, "fast_ms", 1000);
            openMs = options.SyncOpenMs > 0 ? options.SyncOpenMs : Milliseconds(sync, "open_ms", 2000);
            roomId = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(room, "id"));
            syncPath = "/api/v3/p2p/rooms/" + roomId;
            var me = GameFuseP2PPlayer.From(GameFuseMultiplayerBridgeEvents.Get(room, "me"), true);
            meId = me.Id;
            // my options are on my entry of the room's player list
            foreach (var p in RoomPlayers(room, player => true)) if (p.Id == meId) me = p;
            session.Attach(this, GameFuseMultiplayerBridgeEvents.Get(room, "code") as string, me);
        }

        public string Transport { get { return "direct"; } }
        public bool HostSendsPlayers { get { return true; } }

        private static int Milliseconds(IDictionary<string, object> sync, string key, int fallback)
        {
            long value = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(sync, key));
            return value > 0 ? (int)value : fallback;
        }

        private static IList<GameFuseP2PIceServer> IceServersFrom(object value)
        {
            var list = new List<GameFuseP2PIceServer>();
            var items = value as IList<object>;
            if (items == null) return list;
            foreach (var item in items)
            {
                var map = item as IDictionary<string, object>;
                if (map == null) continue;
                var urls = new List<string>();
                var given = GameFuseMultiplayerBridgeEvents.Get(map, "urls");
                if (given is string) urls.Add((string)given);
                else if (given is IList<object>) foreach (var url in (IList<object>)given) if (url is string) urls.Add((string)url);
                if (urls.Count == 0) continue;
                list.Add(new GameFuseP2PIceServer
                {
                    Urls = urls.ToArray(),
                    Username = GameFuseMultiplayerBridgeEvents.Get(map, "username") as string,
                    Credential = GameFuseMultiplayerBridgeEvents.Get(map, "credential") as string,
                });
            }
            return list;
        }

        public void Start(IDictionary<string, object> room)
        {
            lastSyncOkMs = clock.ElapsedMilliseconds;
            ApplyRoom(room);
            var ignored = SyncLoop();
        }

        #region the sync call
        private async Task SyncLoop()
        {
            bool lastOk = true;
            bool wasIdle = false;
            while (true)
            {
                Task woken;
                int interval;
                bool needed;
                lock (gate)
                {
                    if (stopped) return;
                    needed = SyncNeeded();
                    // A host with a player on their way in answers them quickly.
                    interval = isHost ? (SomeoneOnTheirWayIn() ? fastMs : openMs) : fastMs;
                    if ((outgoing.Count > 0 && lastOk) || wasIdle) interval = 0; // an offer or an answer goes at once; so does the first call after a rest
                    wake = new TaskCompletionSource<bool>(); // no thread pool: WebGL has none
                    woken = wake.Task;
                    if (!needed) outgoing.Clear(); // connected: nothing left to say to GameFuse
                }
                if (!needed)
                {
                    // Connected (and, for the host, the session is locked and everyone is in):
                    // no calls to GameFuse until a connection drops.
                    wasIdle = true;
                    await woken;
                    lock (gate) lastSyncOkMs = clock.ElapsedMilliseconds; // the 30 seconds count only while calling
                    continue;
                }
                wasIdle = false;
                if (interval > 0) await Task.WhenAny(owner.Delay(interval), woken);

                var body = new Dictionary<string, object>();
                List<object> sending = null;
                string saying = null;
                lock (gate)
                {
                    if (stopped) return;
                    if (!SyncNeeded()) continue; // got connected while waiting
                    if (isHost)
                    {
                        var open = ConnectedIds();
                        body["connected"] = open;
                        saying = Key(open);
                    }
                    if (outgoing.Count > 0)
                    {
                        sending = outgoing.GetRange(0, Math.Min(10, outgoing.Count));
                        outgoing.RemoveRange(0, sending.Count);
                        body["signals"] = sending;
                    }
                    if (!isHost && hostLost)
                    {
                        body["host_lost"] = true;
                        body["epoch"] = hostLostEpoch;
                    }
                }
                GameFuseP2PMultiplayer.Answer answer;
                bool reached = true;
                try
                {
                    syncCalls++;
                    answer = await owner.Call("POST", syncPath + "/sync", body, true);
                }
                catch (Exception)
                {
                    answer = default(GameFuseP2PMultiplayer.Answer);
                    reached = false;
                }
                lastOk = reached && answer.Ok;
                lock (gate)
                {
                    if (stopped) return;
                    if (lastOk)
                    {
                        lastSyncOkMs = clock.ElapsedMilliseconds;
                        if (isHost) connectedSaid = saying;
                        var room = GameFuseMultiplayerBridgeEvents.Get(answer.Body, "room") as IDictionary<string, object>;
                        if (room != null) ApplyRoom(room);
                        var signals = GameFuseMultiplayerBridgeEvents.Get(answer.Body, "signals") as IList<object>;
                        if (signals != null && !stopped) foreach (var signal in signals) TakeSignal(signal as IDictionary<string, object>);
                    }
                    else
                    {
                        if (reached && answer.Status >= 400 && answer.Status < 500 && answer.Status != 404 && answer.Status != 429)
                        {
                            // GameFuse refuses this player (the game was switched off, the token is no longer good): no use trying again.
                            session.LinkClosed("lost", answer.Error("GameFuse refused the session's call (" + answer.Status + ").").Message);
                            return;
                        }
                        if (sending != null) outgoing.InsertRange(0, sending); // not delivered: send them again
                        if (reached && answer.Status == 404)
                        {
                            // No longer in the room (or the room is gone). A room that is closed was ended by the host.
                            var room = GameFuseMultiplayerBridgeEvents.Get(answer.Body, "room") as IDictionary<string, object>;
                            bool ended = room != null && GameFuseMultiplayerBridgeEvents.Get(room, "status") as string == "closed"
                                && GameFuseMultiplayerBridgeEvents.Get(room, "close_reason") as string == "ended";
                            session.LinkClosed(ended ? "ended" : "lost", ended ? null : "You are no longer in the session.");
                            return;
                        }
                    }
                    if (stopped) return;
                    long now = clock.ElapsedMilliseconds;
                    if (lastOk) CheckConnectFailed(now);
                    if (lost && now - lostAtMs > options.ReconnectSeconds * 1000)
                    {
                        session.LinkClosed("lost", CouldNotConnect);
                        return;
                    }
                    if (now - lastSyncOkMs > NoSyncMs)
                    {
                        session.LinkClosed("lost", "Could not reach GameFuse for 30 seconds.");
                        return;
                    }
                    if (session.FromQueue && !session.SawOthers && now > options.QueueWaitSeconds * 1000)
                    {
                        session.LinkClosed("no_match", "Nobody else joined the queue in " + options.QueueWaitSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " seconds.");
                        return;
                    }
                }
            }
        }

        // Is there a reason to call GameFuse now? (P2P-CONTRACT.md, "When to call sync".)
        private bool SyncNeeded()
        {
            if (!isHost) return !hostOpen; // a client: only while it has no open connection to the host
            if (status == "open") return true; // players may still come
            foreach (var item in roomPlayers)
            {
                long id = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(item as IDictionary<string, object>, "id"));
                Client client;
                if (id != meId && !(clients.TryGetValue(id, out client) && client.Open)) return true; // someone is not connected
            }
            return connectedSaid != Key(ConnectedIds()); // GameFuse does not know the list as it is now
        }

        // The host: the players whose connection to me is open.
        private List<object> ConnectedIds()
        {
            var ids = new List<long>();
            foreach (var client in clients.Values) if (client.Open) ids.Add(client.Id);
            ids.Sort();
            var list = new List<object>();
            foreach (var id in ids) list.Add(id);
            return list;
        }

        private static string Key(List<object> ids)
        {
            return string.Join(",", ids);
        }

        /// <summary>For tests: how many sync calls this session has made.</summary>
        internal int SyncCalls { get { return syncCalls; } }

        // Sync now: there is an offer or an answer to send, or a connection closed.
        private void Wake()
        {
            var waiting = wake;
            if (waiting != null) waiting.TrySetResult(true);
        }

        // The host: a player GameFuse has seen lately has no open connection to me yet.
        private bool SomeoneOnTheirWayIn()
        {
            foreach (var item in roomPlayers)
            {
                var map = item as IDictionary<string, object>;
                long id = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "id"));
                Client client;
                if (id != meId && IsPresent(map) && !(clients.TryGetValue(id, out client) && client.Open)) return true;
            }
            return false;
        }

        private static bool IsPresent(IDictionary<string, object> player)
        {
            return GameFuseMultiplayerBridgeEvents.Get(player, "present") is bool present && present;
        }

        private static List<GameFuseP2PPlayer> RoomPlayers(IDictionary<string, object> room, Func<IDictionary<string, object>, bool> connected)
        {
            var list = new List<GameFuseP2PPlayer>();
            var items = GameFuseMultiplayerBridgeEvents.Get(room, "players") as IList<object>;
            if (items == null) return list;
            foreach (var item in items)
            {
                var map = item as IDictionary<string, object>;
                if (map == null) continue;
                list.Add(GameFuseP2PPlayer.From(map, connected(map)));
            }
            return list;
        }

        // The room as GameFuse has it now: who is in, who the host is, the round.
        private void ApplyRoom(IDictionary<string, object> room)
        {
            lock (gate)
            {
                if (stopped) return;
                status = GameFuseMultiplayerBridgeEvents.Get(room, "status") as string ?? status;
                if (status == "closed")
                {
                    session.LinkClosed("ended", null);
                    return;
                }
                roomPlayers = GameFuseMultiplayerBridgeEvents.Get(room, "players") as IList<object> ?? roomPlayers;
                bool inRoom = false;
                foreach (var item in roomPlayers)
                {
                    if (GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(item as IDictionary<string, object>, "id")) == meId) inRoom = true;
                }
                if (!inRoom)
                {
                    session.LinkClosed("lost", "You are no longer in the session.");
                    return;
                }
                session.LinkRound(GameFuseP2PRound.From(GameFuseMultiplayerBridgeEvents.Get(room, "round")));
                long newHost = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(room, "host_id"));
                long newEpoch = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(room, "epoch"));
                bool changed = first || newHost != hostId || newEpoch != epoch;
                first = false;
                hostId = newHost;
                epoch = newEpoch;
                if (changed)
                {
                    bool wasHost = isHost;
                    bool wasOpen = hostOpen;
                    isHost = hostId == meId;
                    if (hostLost && hostLostEpoch != epoch) hostLost = false; // that host is gone; this is a new one
                    outgoing.Clear(); // offers and answers of the epoch before are of no use now
                    if (isHost)
                    {
                        // I am the host (from the start, or after a change): wait for the others' offers.
                        DropHostPeer();
                        lost = false;
                        HostPlayers();
                        session.LinkHost(hostId);
                        session.LinkUp();
                    }
                    else
                    {
                        if (wasHost) DropClients();
                        waitingSinceMs.Clear(); // only the host tells of a player who could not connect
                        connectFailedSaid.Clear();
                        if ((wasHost || wasOpen) && !lost)
                        {
                            // the host changed under me: connect to the new one
                            lost = true;
                            lostAtMs = clock.ElapsedMilliseconds;
                            session.LinkDown();
                        }
                        DropHostPeer();
                        ClientPlayers();
                        session.LinkHost(hostId);
                        tries = 0;
                        Offer();
                    }
                }
                else if (isHost)
                {
                    HostPlayers();
                }
                else
                {
                    ClientPlayers();
                }
            }
        }

        // A client that is not connected goes by what GameFuse knows; a connected one by the host's list (frame "p").
        private void ClientPlayers()
        {
            if (hostOpen) return;
            var list = new List<GameFuseP2PPlayer>();
            foreach (var item in roomPlayers)
            {
                var map = item as IDictionary<string, object>;
                if (map != null) list.Add(GameFuseP2PPlayer.From(map, IsPresent(map)));
            }
            session.LinkPlayers(list);
        }

        private void TakeSignal(IDictionary<string, object> signal)
        {
            var data = GameFuseMultiplayerBridgeEvents.Get(signal, "data") as IDictionary<string, object>;
            if (data == null || GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(data, "epoch")) != epoch) return;
            long from = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(signal, "from"));
            var kind = GameFuseMultiplayerBridgeEvents.Get(data, "t") as string;
            var sdp = GameFuseMultiplayerBridgeEvents.Get(data, "sdp") as string;
            if (sdp == null) return;
            var id = GameFuseMultiplayerBridgeEvents.Get(data, "id");
            if (kind == "offer" && isHost)
            {
                Answer(from, sdp, id);
            }
            else if (kind == "answer" && !isHost && from == hostId && hostPeer != null && !hostOpen)
            {
                // An answer to an offer older than my newest one is of no use (one with no id is taken).
                if (id != null && Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture) != offerId) return;
                var ignored = Guarded(hostPeer.SetAnswer(sdp));
            }
        }

        private static async Task Guarded(Task task)
        {
            try { await task; } catch (Exception) { } // the try's own time limit covers a failed connection
        }
        #endregion

        #region as a client
        // One try to connect to the host: a new peer connection, an offer, and a time limit.
        private void Offer()
        {
            DropHostPeer();
            int number = ++offerNumber;
            long to = hostId;
            long at = epoch;
            IGameFuseP2PPeer peer;
            try
            {
                peer = options.PeerFactory.Create(iceServers);
            }
            catch (Exception error)
            {
                session.LinkClosed("lost", "Could not make a connection: " + error.Message);
                return;
            }
            hostPeer = peer;
            peer.OnState = state => HostPeerState(number, state);
            peer.OnMessage = text => HostPeerMessage(number, text);
            var ignored = OfferAndWait(peer, number, to, at);
        }

        private async Task OfferAndWait(IGameFuseP2PPeer peer, int number, long to, long at)
        {
            bool offered = false;
            try
            {
                var sdp = await peer.CreateOffer();
                lock (gate)
                {
                    if (stopped || number != offerNumber) return;
                    offerId = Guid.NewGuid().ToString("N");
                    outgoing.Add(new Dictionary<string, object>
                    {
                        { "to", to },
                        { "data", new Dictionary<string, object> { { "t", "offer" }, { "sdp", sdp }, { "epoch", at }, { "id", offerId } } },
                    });
                    offered = true;
                }
                Wake();
            }
            catch (Exception)
            {
                // counts as a try that failed
            }
            await owner.Delay(offered ? (int)(options.ConnectSeconds * 1000) : 1000);
            lock (gate)
            {
                if (stopped || number != offerNumber || hostOpen) return;
                tries++;
                if (tries >= options.ConnectTries && !lost)
                {
                    session.LinkClosed("lost", CouldNotConnect);
                    return;
                }
                Offer(); // while reconnecting, the 30 seconds since the loss are the limit
            }
        }

        private void HostPeerState(int number, string state)
        {
            lock (gate)
            {
                if (stopped || number != offerNumber) return;
                switch (state)
                {
                    case "closed":
                    case "failed":
                        LostHost();
                        return;
                    case "connected":
                        disconnects++;
                        return;
                    case "disconnected":
                        var ignored = LostHostIfStillDisconnected(number, ++disconnects);
                        return;
                }
            }
        }

        private async Task LostHostIfStillDisconnected(int number, int disconnect)
        {
            await owner.Delay(DisconnectedMs);
            lock (gate)
            {
                if (!stopped && number == offerNumber && disconnect == disconnects) LostHost();
            }
        }

        // The open channel to the host is gone, and no "bye" came first.
        private void LostHost()
        {
            if (!hostOpen) return; // a try that failed: its time limit starts the next one
            hostOpen = false;
            if (!lost)
            {
                lost = true;
                lostAtMs = clock.ElapsedMilliseconds;
            }
            session.LinkDown();
            hostLost = true;
            hostLostEpoch = epoch;
            tries = 0;
            Offer();
            Wake();
        }

        // A frame's text is at most 64 KB: a longer one is dropped before it is read.
        private static bool TooLong(string text)
        {
            if (text == null) return true;
            if (text.Length > GameFuseP2PSession.MaxFrameBytes) return true;
            return text.Length * 3 > GameFuseP2PSession.MaxFrameBytes && System.Text.Encoding.UTF8.GetByteCount(text) > GameFuseP2PSession.MaxFrameBytes;
        }

        private void HostPeerMessage(int number, string text)
        {
            if (TooLong(text)) return;
            object frame;
            try { frame = GameFuseMultiplayerJson.Parse(text); }
            catch (FormatException) { return; }
            lock (gate)
            {
                if (stopped || number != offerNumber) return;
                if (!hostOpen)
                {
                    // Connected: the channel is open and the host has it too. (The host's first frames
                    // are the player list and the state. Going by the channel's own "open" is too
                    // early: a host made with com.unity.webrtc loses what arrives in its first moments.)
                    hostOpen = true;
                    tries = 0;
                    hostLost = false;
                    lost = false;
                    session.LinkUp();
                    Wake(); // the sync turns can be slower now
                }
                session.LinkFrame(hostId, frame);
            }
        }

        private void DropHostPeer()
        {
            var peer = hostPeer;
            hostPeer = null;
            hostOpen = false;
            offerNumber++;
            if (peer != null) ClosePeer(peer);
        }

        private static void ClosePeer(IGameFuseP2PPeer peer)
        {
            peer.OnState = null;
            peer.OnMessage = null;
            try { peer.Close(); } catch (Exception) { }
        }
        #endregion

        #region as the host
        // An offer from a player of the room: a new connection for them (in place of an older one), and the answer.
        private void Answer(long from, string offerSdp, object offerId)
        {
            bool inRoom = false;
            foreach (var item in roomPlayers)
            {
                if (GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(item as IDictionary<string, object>, "id")) == from) inRoom = true;
            }
            if (!inRoom || from == meId) return;
            Client old;
            if (clients.TryGetValue(from, out old)) ClosePeer(old.Peer);
            IGameFuseP2PPeer peer;
            try { peer = options.PeerFactory.Create(iceServers); }
            catch (Exception) { clients.Remove(from); HostPlayers(); return; }
            var client = new Client { Id = from, Peer = peer };
            clients[from] = client;
            peer.OnState = state => ClientState(client, state);
            peer.OnMessage = text => ClientMessage(client, text);
            if (old != null && old.Open) HostPlayers();
            var ignored = AnswerLater(client, offerSdp, epoch, offerId);
        }

        private async Task AnswerLater(Client client, string offerSdp, long at, object offerId)
        {
            string sdp;
            try { sdp = await client.Peer.CreateAnswer(offerSdp); }
            catch (Exception) { return; } // the client tries again when its time limit passes
            lock (gate)
            {
                if (stopped || !isHost || at != epoch || !IsCurrent(client)) return;
                outgoing.Add(new Dictionary<string, object>
                {
                    { "to", client.Id },
                    { "data", Signal("answer", sdp, at, offerId) },
                });
            }
            Wake();
        }

        private static Dictionary<string, object> Signal(string kind, string sdp, long at, object id)
        {
            var data = new Dictionary<string, object> { { "t", kind }, { "sdp", sdp }, { "epoch", at } };
            if (id != null) data["id"] = id; // the offer's id, so the client knows which offer this answers
            return data;
        }

        private bool IsCurrent(Client client)
        {
            Client now;
            return clients.TryGetValue(client.Id, out now) && now == client;
        }

        private void ClientState(Client client, string state)
        {
            lock (gate)
            {
                if (stopped || !isHost || !IsCurrent(client)) return;
                switch (state)
                {
                    case "open":
                        if (client.Open) return;
                        client.Open = true;
                        client.Disconnects++;
                        waitingSinceMs.Remove(client.Id); // connected: if they get stuck later, the 20 seconds start again
                        connectFailedSaid.Remove(client.Id);
                        HostPlayers();
                        session.LinkClientOpen(client.Id);
                        return;
                    case "closed":
                    case "failed":
                        DropClient(client);
                        return;
                    case "connected":
                        client.Disconnects++;
                        return;
                    case "disconnected":
                        var ignored = DropClientIfStillDisconnected(client, ++client.Disconnects);
                        return;
                }
            }
        }

        private async Task DropClientIfStillDisconnected(Client client, int disconnect)
        {
            await owner.Delay(DisconnectedMs);
            lock (gate)
            {
                if (!stopped && isHost && IsCurrent(client) && client.Disconnects == disconnect) DropClient(client);
            }
        }

        private void DropClient(Client client)
        {
            clients.Remove(client.Id);
            ClosePeer(client.Peer);
            HostPlayers();
        }

        private void ClientMessage(Client client, string text)
        {
            if (TooLong(text)) return;
            object frame;
            try { frame = GameFuseMultiplayerJson.Parse(text); }
            catch (FormatException) { return; }
            lock (gate)
            {
                if (stopped || !isHost || !IsCurrent(client)) return;
                if (!client.Open) ClientState(client, "open"); // a message can come just before the channel says it is open
                session.LinkFrame(client.Id, frame);
            }
        }

        // The host's player list: the room's players, connected when their channel is open.
        private void HostPlayers()
        {
            var inRoom = new HashSet<long>();
            var list = new List<GameFuseP2PPlayer>();
            foreach (var item in roomPlayers)
            {
                var map = item as IDictionary<string, object>;
                if (map == null) continue;
                long id = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "id"));
                inRoom.Add(id);
                Client client;
                list.Add(GameFuseP2PPlayer.From(map, id == meId || (clients.TryGetValue(id, out client) && client.Open)));
            }
            // a player who left the room: their connection goes too
            foreach (var client in new List<Client>(clients.Values))
            {
                if (inRoom.Contains(client.Id)) continue;
                clients.Remove(client.Id);
                ClosePeer(client.Peer);
            }
            session.LinkPlayers(list);
            Wake(); // who is connected may have changed: GameFuse is told, and a player who dropped is let back in
        }

        private void DropClients()
        {
            foreach (var client in clients.Values) ClosePeer(client.Peer);
            clients.Clear();
            Wake();
        }

        // The host: a player who has been in the room and present for 20 seconds, and whose
        // connection to me never opened in that time, could not connect (a strict NAT, a VPN).
        // The game is told once; again only when they have connected and then cannot once more.
        // Looked at after each sync answer: the host keeps calling while someone is not connected.
        private void CheckConnectFailed(long now)
        {
            if (!isHost) return;
            var inRoom = new HashSet<long>();
            foreach (var item in roomPlayers)
            {
                var map = item as IDictionary<string, object>;
                if (map == null) continue;
                long id = GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "id"));
                if (id == meId) continue;
                inRoom.Add(id);
                Client client;
                if (clients.TryGetValue(id, out client) && client.Open)
                {
                    waitingSinceMs.Remove(id);
                    connectFailedSaid.Remove(id);
                    continue;
                }
                if (!IsPresent(map))
                {
                    waitingSinceMs.Remove(id); // GameFuse has not seen them lately: the 20 seconds start again when it does
                    continue;
                }
                long since;
                if (!waitingSinceMs.TryGetValue(id, out since))
                {
                    waitingSinceMs[id] = now;
                }
                else if (now - since >= ConnectFailedMs && connectFailedSaid.Add(id))
                {
                    session.LinkConnectFailed(id);
                }
            }
            // a player who left the room
            foreach (var id in new List<long>(waitingSinceMs.Keys)) if (!inRoom.Contains(id)) waitingSinceMs.Remove(id);
            connectFailedSaid.IntersectWith(inRoom);
        }
        #endregion

        #region what the session asks
        public void SendToHost(List<object> frame)
        {
            if (hostOpen && hostPeer != null) Send(hostPeer, frame);
        }

        public void SendToClient(long playerId, List<object> frame)
        {
            Client client;
            if (clients.TryGetValue(playerId, out client) && client.Open) Send(client.Peer, frame);
        }

        public void SendToClients(List<object> frame, long exceptId)
        {
            string text = null;
            foreach (var client in clients.Values)
            {
                if (!client.Open || client.Id == exceptId) continue;
                if (text == null) text = GameFuseMultiplayerJson.Serialize(frame);
                try { client.Peer.Send(text); } catch (Exception) { }
            }
        }

        private static void Send(IGameFuseP2PPeer peer, List<object> frame)
        {
            try { peer.Send(GameFuseMultiplayerJson.Serialize(frame)); } catch (Exception) { }
        }

        public async Task Lock()
        {
            var answer = await owner.Call("POST", syncPath + "/lock", new Dictionary<string, object>(), true);
            if (!answer.Ok) throw answer.Error("GameFuse did not lock the session (" + answer.Status + ").");
            Applied(answer);
        }

        public async Task Kick(long playerId, string reason)
        {
            // The "bye" goes first, so the player knows it was kicked before GameFuse stops knowing it.
            Client kicked;
            lock (gate)
            {
                SendToClient(playerId, new List<object> { "bye", "kicked", reason ?? "" });
                if (clients.TryGetValue(playerId, out kicked))
                {
                    clients.Remove(playerId);
                    kicked.Peer.OnState = null;
                    kicked.Peer.OnMessage = null;
                }
            }
            try
            {
                var answer = await owner.Call("POST", syncPath + "/kick", new Dictionary<string, object> { { "user_id", playerId } }, true);
                if (!answer.Ok) throw answer.Error("GameFuse did not kick the player (" + answer.Status + ").");
                Applied(answer);
            }
            finally
            {
                if (kicked != null)
                {
                    await owner.Delay(FlushMs); // so the "bye" arrives
                    ClosePeer(kicked.Peer);
                    lock (gate) if (!stopped && isHost) HostPlayers();
                }
            }
        }

        public async Task End(IList<GameFuseP2PResult> results, IDictionary<string, object> metadata)
        {
            var list = new List<object>();
            if (results != null) foreach (var result in results) if (result != null) list.Add(result.ToJson("user_id"));
            var body = new Dictionary<string, object> { { "results", list } };
            if (metadata != null) body["metadata"] = metadata;
            // GameFuse first: when it does not end the session, the task fails and the session stays open.
            var answer = await owner.Call("POST", syncPath + "/end", body, true);
            if (!answer.Ok) throw answer.Error("GameFuse did not end the session (" + answer.Status + ").");
            lock (gate) SendToClients(new List<object> { "bye", "ended", "" }, 0);
            await owner.Delay(FlushMs);
            session.LinkClosed("ended", null);
        }

        private void Applied(GameFuseP2PMultiplayer.Answer answer)
        {
            var room = GameFuseMultiplayerBridgeEvents.Get(answer.Body, "room") as IDictionary<string, object>;
            if (room != null) ApplyRoom(room);
        }

        public void Shutdown(bool tellGameFuse)
        {
            if (!tellGameFuse)
            {
                Vanish();
                return;
            }
            // GameFuse is told first, so that players who then see the connection close find the new host at once.
            stopped = true;
            Wake();
            var ignored = LeaveThenClose();
        }

        private async Task LeaveThenClose()
        {
            var told = owner.Call("POST", syncPath + "/leave", new Dictionary<string, object>(), true);
            if (owner.Quitting)
            {
                // The game is closing: there is no later. The call is on its way; the connections close now.
                lock (gate)
                {
                    DropHostPeer();
                    DropClients();
                }
            }
            await Guarded(told);
            lock (gate)
            {
                DropHostPeer();
                DropClients();
            }
        }

        public void DropConnections()
        {
            if (isHost)
            {
                DropClients();
                HostPlayers();
            }
            else if (hostOpen)
            {
                var peer = hostPeer;
                hostPeer = null;
                if (peer != null) ClosePeer(peer);
                LostHost();
            }
        }

        public void Vanish()
        {
            stopped = true;
            DropHostPeer();
            DropClients();
            Wake();
        }
        #endregion
    }
}
