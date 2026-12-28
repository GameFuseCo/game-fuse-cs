using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>Transport "relay": the session's frames go through the GameFuse multiplayer
    /// server, in a room of the existing multiplayer client (GameFuseRoom). The room code there
    /// is GameFuse's built-in relay: it passes frames on, says who the host is and saves the
    /// results (P2P-CONTRACT.md section 4).</summary>
    internal sealed class GameFuseP2PRelayLink : IGameFuseP2PLink
    {
        private readonly GameFuseP2PSession session;
        private readonly GameFuseRoom room;
        private readonly IDictionary<string, object> myOptions;
        private List<GameFuseP2PPlayer> players = new List<GameFuseP2PPlayer>();

        public GameFuseP2PRelayLink(GameFuseP2PSession session, GameFuseRoom room, IDictionary<string, object> myOptions)
        {
            this.session = session;
            this.room = room;
            this.myOptions = myOptions;
            var me = room.Me;
            session.Attach(this, room.Code, new GameFuseP2PPlayer(me.Id, me.Name, me.Seat, true, myOptions));
        }

        public string Transport { get { return "relay"; } }
        public bool HostSendsPlayers { get { return false; } }

        public void Start()
        {
            room.OnClosed((reason, detail) => session.LinkClosed(reason == "error" ? "lost" : reason, detail));
            room.OnReconnecting(session.LinkDown);
            room.OnReconnected(() => { if (session.Host != null) session.LinkUp(); });
            room.OnPlayers(list =>
            {
                var now = new List<GameFuseP2PPlayer>();
                foreach (var p in list)
                {
                    // every player's options come with the room's player list; mine I also know myself
                    var theirs = p.Options.Count > 0 || p.Id != room.Me.Id ? p.Options : myOptions;
                    now.Add(new GameFuseP2PPlayer(p.Id, p.Name, p.Seat, p.Connected, theirs));
                }
                lock (session.Gate)
                {
                    players = now;
                    session.LinkPlayers(now);
                }
            });
            room.OnMessage((type, data) =>
            {
                var map = data as IDictionary<string, object>;
                if (type == "host")
                {
                    if (map == null) return;
                    session.LinkHost(GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "id")));
                    if (!room.IsReconnecting) session.LinkUp();
                }
                else if (type == "round") session.LinkRound(GameFuseP2PRound.From(map));
                else if (type == "r") session.LinkFrame(GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(map, "from")), GameFuseMultiplayerBridgeEvents.Get(map, "f"));
            });
        }

        // One message to the multiplayer server: pass this frame on to that player, or with 0 to
        // everyone else (but not to except).
        private void Relay(long to, List<object> frame, long except = 0)
        {
            // the room's messages are not written as JSON, so a part kept as JSON text goes as its value
            var plain = new List<object>(frame.Count);
            foreach (var part in frame) plain.Add(GameFuseMultiplayerJsonText.Plain(part));
            var message = new Dictionary<string, object> { { "to", to }, { "f", plain } };
            if (except != 0) message["except"] = except;
            room.Send("r", message);
        }

        public void SendToHost(List<object> frame)
        {
            Relay(session.HostId, frame);
        }

        public void SendToClient(long playerId, List<object> frame)
        {
            Relay(playerId, frame);
        }

        public void SendToClients(List<object> frame, long exceptId)
        {
            // one message whatever the number of players: 0 is everyone else, but not exceptId
            Relay(0, frame, exceptId == room.Me.Id ? 0 : exceptId);
        }

        public Task Lock()
        {
            room.Send("lock", new Dictionary<string, object>());
            return Task.CompletedTask;
        }

        public Task Kick(long playerId, string reason)
        {
            room.Send("kick", new Dictionary<string, object> { { "id", playerId }, { "reason", reason ?? "" } });
            return Task.CompletedTask;
        }

        // The room saves the results and then closes; the session closes with "ended" when it does.
        public Task End(IList<GameFuseP2PResult> results, IDictionary<string, object> metadata)
        {
            var list = new List<object>();
            if (results != null) foreach (var result in results) if (result != null) list.Add(result.ToJson("userId"));
            var data = new Dictionary<string, object> { { "results", list } };
            if (metadata != null) data["metadata"] = metadata;
            room.Send("end", data);
            return Task.CompletedTask;
        }

        public void Shutdown(bool tellGameFuse)
        {
            if (!room.IsClosed) room.Leave();
        }

        public void DropConnections()
        {
            room.DropConnection();
        }

        public void Vanish()
        {
            room.Abandon();
        }
    }
}
