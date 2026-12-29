using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>What a P2P session's events gave, in order.</summary>
    public class P2PRecorder
    {
        public readonly GameFuseP2PSession Session;
        private readonly List<string> messages = new List<string>();   // "type|data as JSON|from id"
        private readonly List<string> states = new List<string>();     // "state as JSON|patch as JSON"
        private readonly List<string> hosts = new List<string>();      // "host id|isMe"
        public volatile string ClosedReason, ClosedDetail;
        public volatile int Reconnecting;

        public P2PRecorder(GameFuseP2PSession session)
        {
            Session = session;
            session.OnMessage((type, data, from) => { lock (messages) messages.Add(type + "|" + GameFuseMultiplayerJson.Serialize(data) + "|" + from.Id); });
            session.OnState((state, patch) => { lock (states) states.Add(P2PTests.Sorted(state) + "|" + P2PTests.Sorted(patch)); });
            session.OnHost((host, isMe) => { lock (hosts) hosts.Add(host.Id + "|" + isMe); });
            session.OnReconnecting(() => Reconnecting++);
            session.OnClosed((reason, detail) => { ClosedDetail = detail; ClosedReason = reason; });
        }

        public List<string> Messages { get { lock (messages) return new List<string>(messages); } }
        public List<string> States { get { lock (states) return new List<string>(states); } }
        public List<string> Hosts { get { lock (hosts) return new List<string>(hosts); } }
        public long Id { get { return Session.Me.Id; } }
    }

    /// <summary>P2P Multiplayer outside Unity: real sessions against the local test stack (the fake
    /// GameFuse API and the real multiplayer host, which only forwards the players' messages), and
    /// what the client does with each answer GameFuse can give about the game's setup.</summary>
    [Collection("stack")]
    public class P2PTests
    {
        private readonly TestStack stack;

        public P2PTests(TestStack stack)
        {
            this.stack = stack;
        }

        private static Dictionary<string, object> Map(params object[] keysAndValues)
        {
            var map = new Dictionary<string, object>();
            for (int i = 0; i < keysAndValues.Length; i += 2) map[(string)keysAndValues[i]] = keysAndValues[i + 1];
            return map;
        }

        /// <summary>JSON with the keys in order, so two states can be compared as text.</summary>
        public static string Sorted(object value)
        {
            var map = value as IDictionary<string, object>;
            if (map != null) return "{" + string.Join(",", map.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => GameFuseMultiplayerJson.Serialize(k) + ":" + Sorted(map[k]))) + "}";
            var list = value as IList<object>;
            if (list != null) return "[" + string.Join(",", list.Select(Sorted)) + "]";
            return GameFuseMultiplayerJson.Serialize(value);
        }

        private static async Task Until(Func<bool> condition, string what, int seconds = 20)
        {
            var limit = DateTime.UtcNow.AddSeconds(seconds);
            while (!condition())
            {
                if (DateTime.UtcNow > limit) Assert.Fail("Waited " + seconds + " seconds for: " + what);
                await Task.Delay(20);
            }
        }

        // A call with a wrong argument is refused at once (thrown by the call itself, not by its task).
        private static ArgumentException Refused(Func<Task> call)
        {
            try { call(); }
            catch (ArgumentException error) { return error; }
            Assert.Fail("Expected an ArgumentException, but nothing was thrown.");
            return null;
        }

        private static string Queue(string name)
        {
            return name + "-" + Guid.NewGuid().ToString("N").Substring(0, 10);
        }

        private async Task<GameFuseP2PMultiplayer> Guest(string gameId = null, string gameToken = null)
        {
            var p2p = new GameFuseP2PMultiplayer(new GameFuseP2POptions
            {
                GameId = gameId ?? stack.P2PGameId, GameToken = gameToken ?? stack.P2PGameToken, ApiUrl = stack.ApiUrl,
                Storage = new GameFuseMemoryStorage(), // each client is its own guest
                DispatchImmediately = true,
            });
            await p2p.SignInAsGuest();
            return p2p;
        }

        // A private room with this many players in it, everyone connected.
        private async Task<P2PRecorder[]> Room(int players, int maxPlayers)
        {
            var result = new P2PRecorder[players];
            result[0] = new P2PRecorder(await (await Guest()).CreateRoom(maxPlayers, Map("skin", "p0")));
            for (int i = 1; i < players; i++) result[i] = new P2PRecorder(await (await Guest()).JoinRoom(result[0].Session.Code, Map("skin", "p" + i)));
            foreach (var r in result)
            {
                await Until(() => r.Session.Players.Count == players && r.Session.Players.All(p => p.Connected), "everyone sees " + players + " connected players");
            }
            return result;
        }

        private static void LeaveAll(params P2PRecorder[] all)
        {
            foreach (var r in all) r.Session.Leave();
        }

        [Fact]
        public async Task JoinQueue_MatchesTwoPlayers_ThroughTheMultiplayerServer_WithARound()
        {
            var queue = Queue("duel");
            var a = new P2PRecorder(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("skin", "red")));
            Assert.True(a.Session.IsHost, "the first player in is the host");
            Assert.Equal("relay", a.Session.Transport);
            var b = new P2PRecorder(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("skin", "blue")));
            Assert.Equal("relay", b.Session.Transport);
            Assert.Equal(a.Session.Code, b.Session.Code);
            Assert.Equal(6, a.Session.Code.Length);
            Assert.False(b.Session.IsHost);
            Assert.Equal(a.Id, b.Session.Host.Id);
            Assert.Equal(new[] { 0, 1 }, new[] { a.Session.Me.Seat, b.Session.Me.Seat });

            foreach (var r in new[] { a, b })
            {
                await Until(() => r.Session.Players.Count == 2 && r.Session.Players.All(p => p.Connected), "both players connected");
                await Until(() => r.Session.Players.All(p => p.Options.ContainsKey("skin")), "everyone's join options");
                Assert.Equal(new[] { "red", "blue" }, r.Session.Players.Select(p => (string)p.Options["skin"]).ToArray());
                await Until(() => r.Session.Round != null && r.Session.Round.GameRoundIds.Count == 2, "the game round GameFuse made");
            }
            Assert.True(a.Session.Round.MultiplayerGameRoundId > 0);
            Assert.Equal(a.Session.Round.MultiplayerGameRoundId, b.Session.Round.MultiplayerGameRoundId);
            Assert.Equal(new[] { a.Id, b.Id }.OrderBy(x => x), b.Session.Round.GameRoundIds.Keys.OrderBy(x => x));
            await Until(() => a.Hosts.Count > 0 && b.Hosts.Count > 0, "the host events");
            Assert.Equal(a.Id + "|True", a.Hosts[0]);
            Assert.Equal(a.Id + "|False", b.Hosts[0]);

            // a third player asking for the same queue gets a session of their own: this one is full
            var c = new P2PRecorder(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1"));
            Assert.NotEqual(a.Session.Code, c.Session.Code);
            Assert.True(c.Session.IsHost);
            // and so does a player who asks for another size or another version of the game
            var d = new P2PRecorder(await (await Guest()).JoinQueue(queue, maxPlayers: 3, clientVersion: "1"));
            var e = new P2PRecorder(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "2"));
            Assert.Equal(3, new[] { c.Session.Code, d.Session.Code, e.Session.Code }.Distinct().Count());
            LeaveAll(a, b, c, d, e);
        }

        [Fact]
        public async Task CreateRoom_AndJoinRoomByCode()
        {
            var room = await Room(3, 4);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            Assert.Equal(6, a.Session.Code.Length);
            Assert.True(a.Session.IsHost, "the player who made the room is the host");
            foreach (var r in room)
            {
                Assert.Equal(a.Session.Code, r.Session.Code);
                Assert.Equal("relay", r.Session.Transport);
                await Until(() => r.Session.Host != null && r.Session.Host.Id == a.Id, "everyone has the same host");
                await Until(() => r.Session.Players.All(p => p.Options.ContainsKey("skin")), "everyone's join options");
                Assert.Equal(new[] { "p0", "p1", "p2" }, r.Session.Players.Select(p => (string)p.Options["skin"]).ToArray());
                Assert.Equal(new[] { 0, 1, 2 }, r.Session.Players.Select(p => p.Seat).ToArray());
            }
            Assert.False(b.Session.IsHost || c.Session.IsHost);

            var notFound = await Assert.ThrowsAsync<GameFuseMultiplayerException>(async () => await (await Guest()).JoinRoom("ZZZZZZ"));
            Assert.Equal("not_found", notFound.Code);
            LeaveAll(room);
        }

        [Fact]
        public async Task Send_SendTo_Broadcast()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];

            b.Session.Send("move", Map("x", 1, "tags", new List<object> { "a", 2L, true, null }));
            await Until(() => a.Messages.Count == 1, "Send goes to the host");
            Assert.Equal("move|{\"x\":1,\"tags\":[\"a\",2,true,null]}|" + b.Id, a.Messages[0]);
            a.Session.Send("self", 5);
            await Until(() => a.Messages.Contains("self|5|" + a.Id), "the host's Send comes to itself");

            a.Session.SendTo(b.Id, "hit", "you");
            await Until(() => b.Messages.Contains("hit|\"you\"|" + a.Id), "the host's SendTo");
            b.Session.SendTo(a.Id, "hit", "me");
            await Until(() => a.Messages.Contains("hit|\"me\"|" + b.Id), "a client's SendTo to the host");
            c.Session.SendTo(b.Id, "psst", 1);
            await Until(() => b.Messages.Contains("psst|1|" + c.Id), "a client's SendTo to another client");

            a.Session.Broadcast("tick", 1);
            await Until(() => b.Messages.Contains("tick|1|" + a.Id) && c.Messages.Contains("tick|1|" + a.Id), "the host's Broadcast reaches both clients");
            b.Session.Broadcast("tock", 2);
            await Until(() => a.Messages.Contains("tock|2|" + b.Id) && c.Messages.Contains("tock|2|" + b.Id), "a client's Broadcast reaches the host and the other client");

            await Task.Delay(300);
            Assert.Equal(new[] { "move", "self", "hit", "tock" }, a.Messages.Select(m => m.Split('|')[0]).ToArray());
            Assert.Equal(new[] { "hit", "psst", "tick" }, b.Messages.Select(m => m.Split('|')[0]).ToArray());
            Assert.Equal(new[] { "tick", "tock" }, c.Messages.Select(m => m.Split('|')[0]).ToArray());
            LeaveAll(room);
        }

        [Fact]
        public async Task SetState_UpdateState_ReachEveryone_AndALatePlayerGetsTheState()
        {
            var a = new P2PRecorder(await (await Guest()).CreateRoom(maxPlayers: 3));
            var b = new P2PRecorder(await (await Guest()).JoinRoom(a.Session.Code));
            await Until(() => a.Session.Players.Count == 2 && a.Session.Players.All(p => p.Connected), "two connected players");

            a.Session.SetState(Map("score", Map("red", 1, "blue", 2), "items", new List<object> { 1L, 2L, 3L }, "phase", "warmup"));
            a.Session.UpdateState(Map("score", Map("red", 5, "green", Map("deep", true)), "phase", null, "items", new List<object> { 9L }));
            var expected = "{\"items\":[9],\"score\":{\"blue\":2,\"green\":{\"deep\":true},\"red\":5}}";
            Assert.Equal(expected, Sorted(a.Session.State));
            await Until(() => Sorted(b.Session.State) == expected, "the client has the same state");
            await Until(() => a.States.Count == 2 && b.States.Count >= 2, "the state events");
            Assert.Equal(expected + "|{\"items\":[9],\"phase\":null,\"score\":{\"green\":{\"deep\":true},\"red\":5}}", a.States[1]);
            Assert.Equal(a.States[1], b.States.Last());
            Assert.EndsWith("|null", a.States[0]);

            var c = new P2PRecorder(await (await Guest()).JoinRoom(a.Session.Code));
            await Until(() => Sorted(c.Session.State) == expected, "the late player has the state");
            a.Session.UpdateState(Map("round", 2));
            await Until(() => Sorted(b.Session.State).Contains("\"round\":2") && Sorted(c.Session.State).Contains("\"round\":2"), "a later change reaches both clients");

            // only the host changes the state
            foreach (var call in new Action[] { () => b.Session.SetState(Map("x", 1)), () => b.Session.UpdateState(Map("x", 1)), () => b.Session.Lock(), () => b.Session.Kick(a.Id), () => b.Session.End() })
            {
                Assert.Equal("not_host", Assert.Throws<GameFuseMultiplayerException>(call).Code);
            }

            // a client that missed a change asks the host for the whole state
            a.Session.MissOneChangeForTests();
            a.Session.UpdateState(Map("round", 3));
            await Until(() => Sorted(b.Session.State).Contains("\"round\":3") && Sorted(c.Session.State).Contains("\"round\":3"), "the clients asked for the whole state and got it");
            LeaveAll(a, b, c);
        }

        [Fact]
        public async Task WhenTheHostLeaves_TheNextPlayerIsTheHost_AndKeepsTheState()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            a.Session.SetState(Map("score", Map("red", 1), "turn", 4));
            var before = Sorted(a.Session.State);
            await Until(() => Sorted(b.Session.State) == before && Sorted(c.Session.State) == before, "the clients have the state");

            a.Session.Leave();
            await Until(() => a.ClosedReason == "left", "the old host is closed with left");
            await Until(() => b.Session.IsHost, "the next seat is the host");
            Assert.Equal(before, Sorted(b.Session.State));
            await Until(() => b.Hosts.Last() == b.Id + "|True" && c.Hosts.Last() == b.Id + "|False", "the host events");
            Assert.Equal(b.Id, c.Session.Host.Id);
            Assert.False(c.Session.IsHost);
            await Until(() => b.Session.Players.Count == 2 && c.Session.Players.Count == 2, "both see the two players left");
            Assert.Equal(0, c.Reconnecting);

            // the new host carries on
            b.Session.UpdateState(Map("turn", 5));
            await Until(() => Sorted(c.Session.State) == "{\"score\":{\"red\":1},\"turn\":5}", "the client follows the new host's state");
            c.Session.Send("ping", 1);
            await Until(() => b.Messages.Contains("ping|1|" + c.Id), "the new host gets messages");
            b.Session.Broadcast("pong", 2);
            await Until(() => c.Messages.Contains("pong|2|" + b.Id), "the new host's messages arrive");
            Assert.Null(b.ClosedReason);
            Assert.Null(c.ClosedReason);
            LeaveAll(b, c);
        }

        [Fact]
        public async Task WhenTheHostVanishes_TheNextPlayerIsTheHost()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            a.Session.SetState(Map("lap", 3));
            await Until(() => Sorted(b.Session.State) == "{\"lap\":3}" && Sorted(c.Session.State) == "{\"lap\":3}", "the clients have the state");

            a.Session.Vanish(); // no leave, no goodbye: as a game that was killed
            await Until(() => b.Session.IsHost, "the next seat becomes the host", 30);
            await Until(() => c.Session.Host != null && c.Session.Host.Id == b.Id, "the other client follows", 30);
            Assert.Equal("{\"lap\":3}", Sorted(b.Session.State));
            b.Session.UpdateState(Map("lap", 4));
            await Until(() => Sorted(c.Session.State) == "{\"lap\":4}", "the client follows the new host's state", 30);
            LeaveAll(b, c);
        }

        [Fact]
        public async Task Lock_ThenNobodyElseCanJoin()
        {
            var room = await Room(2, 4);
            await room[0].Session.Lock();
            await Task.Delay(300);
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(async () => await (await Guest()).JoinRoom(room[0].Session.Code));
            Assert.Equal("full", error.Code);
            Assert.Equal(2, room[0].Session.Players.Count);
            Assert.Null(room[0].ClosedReason);
            Assert.Null(room[1].ClosedReason);
            LeaveAll(room);
        }

        [Fact]
        public async Task Kick_ClosesThatPlayerWithTheReason_AndTheOthersStay()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            await a.Session.Kick(b.Id, "afk");
            await Until(() => b.ClosedReason != null, "the kicked player is closed");
            Assert.Equal("kicked", b.ClosedReason);
            Assert.Equal("afk", b.ClosedDetail);
            await Until(() => a.Session.Players.Count == 2 && c.Session.Players.Count == 2, "the others see two players");
            Assert.DoesNotContain(a.Session.Players, p => p.Id == b.Id);
            c.Session.Send("still", 1);
            await Until(() => a.Messages.Contains("still|1|" + c.Id), "the session goes on");
            Assert.Null(c.ClosedReason);
            Assert.NotNull(Refused(() => a.Session.Kick(a.Id)));
            LeaveAll(a, c);
        }

        [Fact]
        public async Task End_WithResults_ClosesEveryoneWithEnded()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            await Until(() => a.Session.Round != null && a.Session.Round.GameRoundIds.Count == 3, "the round");
            await a.Session.End(new List<GameFuseP2PResult>
            {
                new GameFuseP2PResult(a.Id, score: 7, place: 1),
                new GameFuseP2PResult(b.Id, score: 3, place: 2, metadata: Map("hits", 2)),
                new GameFuseP2PResult(c.Id, place: 3),
            }, Map("map", "x"));
            foreach (var r in room)
            {
                await Until(() => r.ClosedReason != null, "everyone is closed");
                Assert.Equal("ended", r.ClosedReason);
                Assert.True(r.Session.IsClosed);
            }
            // nothing is sent or thrown after the end
            b.Session.Send("late", 1);
            a.Session.SetState(Map("late", true));
            await a.Session.End();
        }

        [Fact]
        public async Task Leave_ClosesWithLeft_AndTheOthersPlayOn()
        {
            var room = await Room(3, 3);
            P2PRecorder a = room[0], b = room[1], c = room[2];
            b.Session.Leave();
            await Until(() => b.ClosedReason != null, "the player who left is closed");
            Assert.Equal("left", b.ClosedReason);
            Assert.True(b.Session.IsClosed);
            await Until(() => a.Session.Players.Count == 2 && c.Session.Players.Count == 2, "the others see two players");
            Assert.True(a.Session.IsHost, "the host did not change");
            a.Session.SetState(Map("n", 2));
            await Until(() => Sorted(c.Session.State) == "{\"n\":2}", "the state still reaches the client who stayed");
            Assert.Null(a.ClosedReason);
            Assert.Null(c.ClosedReason);
            LeaveAll(a, c);
            await Until(() => a.ClosedReason == "left" && c.ClosedReason == "left", "everyone who leaves is closed with left");
        }

        [Fact]
        public async Task LeaveQueue_ClosesTheWaitingSession_AndStopsAJoinThatHasNotAnswered()
        {
            var p2p = await Guest();
            var a = new P2PRecorder(await p2p.JoinQueue(Queue("alone")));
            p2p.LeaveQueue();
            await Until(() => a.ClosedReason != null, "the waiting session closes");
            Assert.Equal("left", a.ClosedReason);

            var joining = p2p.JoinQueue(Queue("gone"));
            p2p.LeaveQueue();
            Assert.Equal("cancelled", (await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => joining)).Code);
        }

        [Fact]
        public async Task ASessionHas2To32Players()
        {
            var p2p = await Guest();
            Assert.Contains("2 to 32", Refused(() => p2p.JoinQueue("big", maxPlayers: 33)).Message);
            Assert.Contains("2 to 32", Refused(() => p2p.CreateRoom(maxPlayers: 33)).Message);
            Assert.Contains("2 to 32", Refused(() => p2p.CreateRoom(maxPlayers: 1)).Message);
            var big = await p2p.CreateRoom(maxPlayers: 32);
            Assert.True(big.IsHost);
            big.Leave();
        }

        [Fact]
        public async Task AGameSetToRoomCodeOnServers_SaysWrongSetup()
        {
            var servers = await Guest(stack.GameId, stack.GameToken);
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => servers.JoinQueue("1v1"));
            Assert.Equal("wrong_setup", error.Code);
        }

        #region what GameFuse says about the game's setup (no network)
        private sealed class FakeGameFuse : IGameFuseP2PHttp
        {
            private readonly string configJson;
            public readonly List<string> Calls = new List<string>();

            public FakeGameFuse(string configJson)
            {
                this.configJson = configJson;
            }

            public Task<GameFuseP2PHttpAnswer> Send(string method, string url, string bodyJson, IDictionary<string, string> headers)
            {
                string path = new Uri(url).AbsolutePath;
                lock (Calls) Calls.Add(method + " " + path);
                if (path == "/api/v3/users/guest") return Task.FromResult(new GameFuseP2PHttpAnswer { Status = 200, Text = "{\"id\":1,\"authentication_token\":\"guest-token\"}" });
                if (path == "/api/v3/p2p/config") return Task.FromResult(new GameFuseP2PHttpAnswer { Status = 200, Text = configJson });
                return Task.FromResult(new GameFuseP2PHttpAnswer { Status = 404, Text = "{\"error\":\"No such route.\"}" });
            }
        }

        private static async Task<GameFuseP2PMultiplayer> GuestOf(FakeGameFuse gameFuse)
        {
            var p2p = new GameFuseP2PMultiplayer(new GameFuseP2POptions { GameId = "7", GameToken = "token", ApiUrl = "http://gamefuse.test", Http = gameFuse, DispatchImmediately = true });
            await p2p.SignInAsGuest();
            return p2p;
        }

        private static Func<Task>[] Joins(GameFuseP2PMultiplayer p2p)
        {
            return new Func<Task>[] { () => p2p.JoinQueue("1v1"), () => p2p.CreateRoom(), () => p2p.JoinRoom("K7M2QX") };
        }

        [Theory]
        [InlineData("\"direct\"", "direct")]
        [InlineData("\"mesh\"", "mesh")]
        [InlineData("\"\"", "")]
        [InlineData("7", "7")]
        [InlineData("true", "True")]
        public async Task AWayToConnectThisSdkDoesNotKnowFailsTheJoin(string transportJson, string named)
        {
            var gameFuse = new FakeGameFuse("{\"enabled\":true,\"kind\":\"p2p\",\"transport\":" + transportJson + ",\"ice_servers\":[],\"max_players\":32}");
            var p2p = await GuestOf(gameFuse);
            foreach (var join in Joins(p2p))
            {
                var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(join);
                Assert.Contains("\"" + named + "\"", error.Message);
                Assert.Contains("Update the GameFuse SDK", error.Message);
            }
            // nothing was tried: GameFuse was asked for the settings, once for each join, and no more
            Assert.Equal(new[] { "POST /api/v3/users/guest", "GET /api/v3/p2p/config", "GET /api/v3/p2p/config", "GET /api/v3/p2p/config" }, gameFuse.Calls);
        }

        [Fact]
        public async Task NoWayToConnect_SaysMultiplayerIsOff_OrThatTheGameUsesRoomCode()
        {
            var off = await GuestOf(new FakeGameFuse("{\"enabled\":false,\"kind\":null,\"transport\":null,\"ice_servers\":[],\"max_players\":32}"));
            foreach (var join in Joins(off))
            {
                var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(join);
                Assert.Equal("not_enabled", error.Code);
                Assert.Contains("not switched on", error.Message);
            }

            var servers = await GuestOf(new FakeGameFuse("{\"enabled\":true,\"kind\":\"servers\",\"transport\":null,\"ice_servers\":[],\"max_players\":32}"));
            foreach (var join in Joins(servers))
            {
                var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(join);
                Assert.Equal("wrong_setup", error.Code);
                Assert.Contains("choose P2P Multiplayer on the game's Multiplayer tab", error.Message);
                Assert.DoesNotContain("relay", error.Message); // there is one P2P Multiplayer setup
            }

            // no "transport" in the answer at all is the same as null
            var bare = await GuestOf(new FakeGameFuse("{\"enabled\":true}"));
            Assert.Equal("wrong_setup", (await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => bare.CreateRoom())).Code);
        }

        [Fact]
        public async Task GameFuseRefusingTheSettingsFailsTheJoinWithItsReason()
        {
            var p2p = new GameFuseP2PMultiplayer(new GameFuseP2POptions { GameId = "7", GameToken = "token", ApiUrl = "http://gamefuse.test", DispatchImmediately = true, Http = new Refusing() });
            p2p.UseToken("a-token");
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => p2p.JoinQueue("1v1"));
            Assert.Equal("country_not_allowed", error.Code);
            Assert.Equal(403, error.Status);
            Assert.Equal("Not in your country.", error.Message);
        }

        private sealed class Refusing : IGameFuseP2PHttp
        {
            public Task<GameFuseP2PHttpAnswer> Send(string method, string url, string bodyJson, IDictionary<string, string> headers)
            {
                return Task.FromResult(new GameFuseP2PHttpAnswer { Status = 403, Text = "{\"error\":\"Not in your country.\",\"reason\":\"country_not_allowed\"}" });
            }
        }
        #endregion

        [Theory]
        [InlineData("{\"a\":\"b\"}", "{\"a\":\"c\"}", "{\"a\":\"c\"}")]
        [InlineData("{\"a\":\"b\"}", "{\"a\":null}", "{}")]
        [InlineData("{\"a\":{\"b\":\"c\"}}", "{\"a\":{\"b\":\"d\",\"c\":null}}", "{\"a\":{\"b\":\"d\"}}")]
        [InlineData("{\"a\":[{\"b\":\"c\"}]}", "{\"a\":[1]}", "{\"a\":[1]}")]
        [InlineData("{\"a\":\"foo\"}", "\"bar\"", "\"bar\"")]
        [InlineData("{}", "{\"a\":{\"bb\":{\"ccc\":null}}}", "{\"a\":{\"bb\":{}}}")]
        public void MergePatch_FollowsRfc7396(string target, string patch, string expected)
        {
            Assert.Equal(expected, Sorted(GameFuseP2PMergePatch.Apply(GameFuseMultiplayerJson.Parse(target), GameFuseMultiplayerJson.Parse(patch))));
        }
    }
}
