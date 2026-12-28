using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace GameFuse.Tests
{
    /// <summary>Real P2P Multiplayer sessions against the local test stack, once with players
    /// connected directly (real com.unity.webrtc peer connections between clients in this Unity
    /// process) and once through the relay (the real multiplayer host).
    ///
    /// The test stack runs with --p2p-fast (a player is "present" for 3 s, a silent host is
    /// replaced after 1.5 s or 4 s), so the clients here sync faster than GameFuse's 1/2/5 s.</summary>
    [TestFixture("direct")]
    [TestFixture("relay")]
    public class P2PTests
    {
        private readonly string transport;
        private readonly List<GameFuseP2PMultiplayer> clients = new List<GameFuseP2PMultiplayer>();
        private readonly List<GameFuseP2PSession> sessions = new List<GameFuseP2PSession>();

        public P2PTests(string transport)
        {
            this.transport = transport;
        }

        private bool Direct { get { return transport == "direct"; } }

        private GameFuseP2PMultiplayer NewClient(Action<GameFuseP2POptions> change = null)
        {
            var options = new GameFuseP2POptions
            {
                GameId = Direct ? P2PTestStack.DirectGameId : P2PTestStack.RelayGameId,
                GameToken = Direct ? P2PTestStack.DirectGameToken : P2PTestStack.RelayGameToken,
                ApiUrl = P2PTestStack.ApiUrl,
                Storage = new GameFuseMemoryStorage(),            // each client is its own guest
                IceServers = new List<GameFuseP2PIceServer>(),    // this machine only: no STUN needed
                SyncFastMs = 250, SyncOpenMs = 400,
            };
            if (change != null) change(options);
            var p2p = new GameFuseP2PMultiplayer(GameFuseP2PMultiplayerUnity.UnityOptions(options));
            GameFuseMultiplayerDispatcher.Register(p2p);
            clients.Add(p2p);
            return p2p;
        }

        private async Task<GameFuseP2PMultiplayer> Guest(Action<GameFuseP2POptions> change = null)
        {
            var p2p = NewClient(change);
            await p2p.SignInAsGuest();
            return p2p;
        }

        private SessionRecorder Record(GameFuseP2PSession session)
        {
            sessions.Add(session);
            return new SessionRecorder(session);
        }

        [SetUp]
        public void SkipDirectWithoutWebRtc()
        {
            if (Direct && !GameFuseP2PMultiplayerUnity.CanConnectDirectly && !TestContext.CurrentContext.Test.Name.StartsWith("Direct_WithoutPeerConnections"))
            {
                Assert.Ignore("This project has no com.unity.webrtc package, so players cannot connect directly.");
            }
        }

        [TearDown]
        public void LeaveAll()
        {
            foreach (var session in sessions) session.Leave();
            sessions.Clear();
            foreach (var p2p in clients)
            {
                p2p.DispatchEvents();
                GameFuseMultiplayerDispatcher.Unregister(p2p);
            }
            clients.Clear();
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

        private async Task<SessionRecorder[]> Room(int players, int maxPlayers)
        {
            var result = new SessionRecorder[players];
            result[0] = Record(await (await Guest()).CreateRoom(maxPlayers, Map("skin", "p0")));
            for (int i = 1; i < players; i++)
            {
                result[i] = Record(await (await Guest()).JoinRoom(result[0].Session.Code, Map("skin", "p" + i)));
            }
            foreach (var r in result)
            {
                await P2PTestRun.Until(() => r.Session.Players.Count == players && r.Session.Players.All(p => p.Connected), "everyone sees " + players + " connected players");
            }
            return result;
        }

        [UnityTest]
        public IEnumerator TwoPlayersInAQueue_Send_SendTo_Broadcast_AndTheRound()
        {
            return P2PTestRun.Async(async () =>
            {
                var queue = "duel-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                var a = Record(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("skin", "red")));
                Assert.IsTrue(a.Session.IsHost, "the first player in is the host");
                Assert.AreEqual(transport, a.Session.Transport);
                var b = Record(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("skin", "blue")));
                Assert.AreEqual(a.Session.Code, b.Session.Code);
                Assert.AreEqual(6, a.Session.Code.Length);
                Assert.IsFalse(b.Session.IsHost);
                Assert.AreEqual(a.Session.Me.Id, b.Session.Host.Id);
                Assert.AreEqual(0, a.Session.Me.Seat);
                Assert.AreEqual(1, b.Session.Me.Seat);

                await P2PTestRun.Until(() => a.Session.Players.Count == 2 && a.Session.Players.All(p => p.Connected), "the host sees both players connected");
                await P2PTestRun.Until(() => b.Session.Players.Count == 2 && b.Session.Players.All(p => p.Connected), "the client sees both players connected");
                Assert.AreEqual(new[] { a.Session.Me.Id, b.Session.Me.Id }, b.Session.Players.Select(p => p.Id).ToArray());
                Assert.AreEqual("blue", b.Session.Me.Options["skin"]);
                Assert.AreEqual("blue", a.Session.Players[1].Options["skin"], "the host sees what the others joined with (relay too)");
                await P2PTestRun.Until(() => b.Session.Players[0].Options.ContainsKey("skin"), "a client sees what the host joined with (relay too)");
                Assert.AreEqual("red", b.Session.Players[0].Options["skin"]);

                // the round GameFuse made, with a game round for each player
                await P2PTestRun.Until(() => a.Session.Round != null && b.Session.Round != null, "both have the round");
                Assert.Greater(a.Session.Round.MultiplayerGameRoundId, 0);
                Assert.AreEqual(a.Session.Round.MultiplayerGameRoundId, b.Session.Round.MultiplayerGameRoundId);
                CollectionAssert.AreEquivalent(new[] { a.Session.Me.Id, b.Session.Me.Id }, b.Session.Round.GameRoundIds.Keys);
                Assert.GreaterOrEqual(a.Rounds.Count, 1, "the round event fired");

                // the host event: fired once the host is known, and IsHost is already right then
                await P2PTestRun.Until(() => a.Hosts.Count > 0 && b.Hosts.Count > 0, "the host events");
                Assert.AreEqual(a.Session.Me.Id + "|True", a.Hosts[0]);
                Assert.AreEqual(a.Session.Me.Id + "|False", b.Hosts[0]);
                Assert.IsTrue(a.IsHostAtHostEvent[0]);

                long aId = a.Session.Me.Id, bId = b.Session.Me.Id;
                b.Session.Send("move", Map("x", 1, "tags", new List<object> { "a", 2L, true, null }));
                await P2PTestRun.Until(() => a.Messages.Count == 1, "the host gets the client's message");
                Assert.AreEqual("move|{\"x\":1,\"tags\":[\"a\",2,true,null]}|" + bId, a.Messages[0]);

                a.Session.Send("self", 5);
                await P2PTestRun.Until(() => a.Messages.Count == 2, "the host's Send comes to itself");
                Assert.AreEqual("self|5|" + aId, a.Messages[1]);

                a.Session.SendTo(bId, "hit", "you");
                b.Session.SendTo(aId, "hit", "me");
                a.Session.Broadcast("tick", 1);
                b.Session.Broadcast("tock", 2);
                await P2PTestRun.Until(() => a.Messages.Count == 4 && b.Messages.Count == 2, "SendTo and Broadcast arrive");
                Assert.AreEqual(new[] { "hit|\"you\"|" + aId, "tick|1|" + aId }, b.Messages.ToArray());
                Assert.AreEqual(new[] { "hit|\"me\"|" + bId, "tock|2|" + bId }, a.Messages.Skip(2).ToArray());

                // events run on Unity's main thread
                int main = System.Threading.Thread.CurrentThread.ManagedThreadId;
                Assert.IsTrue(a.Threads.Concat(b.Threads).All(t => t == main), "events run on the main thread");

                // a third player asking for the same queue gets a session of their own: this one is full
                var c = Record(await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1"));
                Assert.AreNotEqual(a.Session.Code, c.Session.Code);
                Assert.IsTrue(c.Session.IsHost);
            });
        }

        [UnityTest]
        public IEnumerator MessagesSentRightAfterJoiningArrive()
        {
            return P2PTestRun.Async(async () =>
            {
                var a = Record(await (await Guest()).CreateRoom(maxPlayers: 3));
                var b = Record(await (await Guest()).JoinRoom(a.Session.Code));
                b.Session.Send("first", 1); // nothing waits for the host to see b as connected
                b.Session.Broadcast("second", 2);
                await P2PTestRun.Until(() => a.Messages.Count == 2, "the host gets what a client sent the moment it was in");
                Assert.AreEqual(new[] { "first|1|" + b.Session.Me.Id, "second|2|" + b.Session.Me.Id }, a.Messages.ToArray());
            });
        }

        [UnityTest]
        public IEnumerator ThreePlayers_MessagesGoThroughTheHost_AndStateReachesEveryone()
        {
            return P2PTestRun.Async(async () =>
            {
                var a = Record(await (await Guest()).CreateRoom(maxPlayers: 3));
                var b = Record(await (await Guest()).JoinRoom(a.Session.Code));
                await P2PTestRun.Until(() => a.Session.Players.Count == 2 && a.Session.Players.All(p => p.Connected), "two connected players");

                // the state: set, then changed in parts
                a.Session.SetState(Map("score", Map("red", 1, "blue", 2), "items", new List<object> { 1L, 2L, 3L }, "phase", "warmup"));
                a.Session.UpdateState(Map("score", Map("red", 5, "green", Map("deep", true)), "phase", null, "items", new List<object> { 9L }));
                var expected = "{\"items\":[9],\"score\":{\"blue\":2,\"green\":{\"deep\":true},\"red\":5}}";
                Assert.AreEqual(expected, Sorted(a.Session.State), "nested objects merge, null removes, lists replace (host)");
                await P2PTestRun.Until(() => Sorted(b.Session.State) == expected, "the client has the same state");
                await P2PTestRun.Until(() => a.States.Count == 2 && b.States.Count >= 2, "the state events");
                Assert.AreEqual(expected + "|{\"items\":[9],\"phase\":null,\"score\":{\"green\":{\"deep\":true},\"red\":5}}", a.States[1], "the host's state event has the patch");
                Assert.AreEqual(a.States[1], b.States[b.States.Count - 1], "the client's state event has the same state and patch");
                Assert.IsTrue(a.States[0].EndsWith("|null"), "a whole new state has no patch");

                // a player who joins later gets the state as it is now
                var c = Record(await (await Guest()).JoinRoom(a.Session.Code));
                await P2PTestRun.Until(() => Sorted(c.Session.State) == expected, "the late player has the state");
                await P2PTestRun.Until(() => c.States.Count > 0, "the late player's state event");
                Assert.IsTrue(c.States[c.States.Count - 1].EndsWith("|null"));
                foreach (var r in new[] { a, b, c })
                {
                    await P2PTestRun.Until(() => r.Session.Players.Count == 3 && r.Session.Players.All(p => p.Connected), "three connected players");
                    await P2PTestRun.Until(() => r.Session.Round != null && r.Session.Round.GameRoundIds.Count == 3, "the round has the late player too");
                }
                a.Session.UpdateState(Map("round", 2));
                await P2PTestRun.Until(() => Sorted(b.Session.State).Contains("\"round\":2") && Sorted(c.Session.State).Contains("\"round\":2"), "a later change reaches both clients");

                long aId = a.Session.Me.Id, bId = b.Session.Me.Id, cId = c.Session.Me.Id;
                int a0 = a.Messages.Count;
                c.Session.SendTo(bId, "psst", 1);
                await P2PTestRun.Until(() => b.Messages.Contains("psst|1|" + cId), "client to client, through the host");
                b.Session.Broadcast("all", 2);
                await P2PTestRun.Until(() => a.Messages.Contains("all|2|" + bId) && c.Messages.Contains("all|2|" + bId), "a client's broadcast reaches the host and the other client");
                a.Session.Broadcast("host", 3);
                await P2PTestRun.Until(() => b.Messages.Contains("host|3|" + aId) && c.Messages.Contains("host|3|" + aId), "the host's broadcast reaches both clients");
                c.Session.Send("up", 4);
                await P2PTestRun.Until(() => a.Messages.Contains("up|4|" + cId), "Send goes to the host");
                await P2PTestRun.Wait(300);
                Assert.AreEqual(a0 + 2, a.Messages.Count, "the host got only what was for it");
                Assert.IsFalse(b.Messages.Any(m => m.StartsWith("all|") || m.StartsWith("up|")), "the sender does not get its own broadcast, nor another's Send");
                Assert.IsFalse(c.Messages.Any(m => m.StartsWith("psst|") || m.StartsWith("up|")));
            });
        }

        [UnityTest]
        public IEnumerator AClientCallingAHostOnlyMethodThrows()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 2);
                var b = room[1].Session;
                var calls = new Action[]
                {
                    () => b.SetState(Map("x", 1)), () => b.UpdateState(Map("x", 1)), () => b.Lock(),
                    () => b.Kick(room[0].Session.Me.Id, "no"), () => b.End(),
                };
                foreach (var call in calls)
                {
                    var error = Assert.Throws<GameFuseMultiplayerException>(() => call());
                    Assert.AreEqual("not_host", error.Code);
                    StringAssert.StartsWith("Only the host can", error.Message);
                }
                await P2PTestRun.Wait(300);
                Assert.IsFalse(room[0].Session.IsClosed);
                Assert.AreEqual("{}", Sorted(room[0].Session.State));
            });
        }

        [UnityTest]
        public IEnumerator AMessageOrStateOver48KbThrows_AndOneJustUnderArrives()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 2);
                var a = room[0];
                var b = room[1];
                var tooBig = new string('x', 49 * 1024);
                StringAssert.Contains("48 KB", Assert.Throws<ArgumentException>(() => b.Session.Send("big", tooBig)).Message);
                StringAssert.Contains("48 KB", Assert.Throws<ArgumentException>(() => a.Session.Broadcast("big", tooBig)).Message);
                StringAssert.Contains("48 KB", Assert.Throws<ArgumentException>(() => a.Session.SetState(Map("blob", tooBig))).Message);
                a.Session.SetState(Map("blob", new string('x', 30 * 1024)));
                StringAssert.Contains("48 KB", Assert.Throws<ArgumentException>(() => a.Session.UpdateState(Map("more", new string('y', 30 * 1024)))).Message);
                Assert.IsFalse(a.Session.State.ContainsKey("more"), "a refused change leaves the state as it was");

                var justUnder = new string('z', 47 * 1024);
                b.Session.Send("big", justUnder);
                a.Session.SetState(Map("blob", justUnder));
                await P2PTestRun.Until(() => a.Messages.Count == 1, "a 47 KB message arrives");
                Assert.AreEqual(justUnder.Length + "big||".Length + 2 + b.Session.Me.Id.ToString().Length, a.Messages[0].Length);
                await P2PTestRun.Until(() => b.Session.State.ContainsKey("blob") && ((string)b.Session.State["blob"]).Length == justUnder.Length, "a 47 KB state arrives");
            });
        }

        [UnityTest]
        public IEnumerator EventsBeforeAListenerAreKeptForTheFirstOne()
        {
            return P2PTestRun.Async(async () =>
            {
                var a = await (await Guest()).CreateRoom(maxPlayers: 2);
                sessions.Add(a);
                var b = await (await Guest()).JoinRoom(a.Code);
                sessions.Add(b);
                await P2PTestRun.Until(() => a.Players.Count == 2 && a.Players.All(p => p.Connected), "connected");
                a.SetState(Map("n", 1));
                a.UpdateState(Map("n", 2));
                a.Broadcast("one", 1);
                a.SendTo(b.Me.Id, "two", 2);
                await P2PTestRun.Until(() => Sorted(b.State) == "{\"n\":2}", "the state arrived");
                await P2PTestRun.Wait(300);

                var heard = new SessionRecorder(b); // the first listeners
                Assert.AreEqual(new[] { "one|1|" + a.Me.Id, "two|2|" + a.Me.Id }, heard.Messages.ToArray(), "the messages, in order");
                Assert.AreEqual(new[] { "{\"n\":2}|null" }, heard.States.ToArray(), "the latest state, once");
                Assert.AreEqual(new[] { a.Me.Id + "|False" }, heard.Hosts.ToArray(), "the host");
                Assert.AreEqual(new[] { 2 }, heard.PlayerCounts.ToArray(), "the latest player list");

                // a removed listener hears no more
                int count = 0;
                var remove = b.OnMessage((type, data, from) => count++);
                a.Broadcast("three", 3);
                await P2PTestRun.Until(() => count == 1, "the second listener hears");
                remove();
                a.Broadcast("four", 4);
                await P2PTestRun.Until(() => heard.Messages.Count == 4, "the first listener still hears");
                Assert.AreEqual(1, count);
            });
        }

        [UnityTest]
        public IEnumerator Lock_ThenNobodyElseCanJoin()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 4);
                await room[0].Session.Lock();
                await P2PTestRun.Wait(300);
                var error = await P2PTestRun.Throws<GameFuseMultiplayerException>(async () => await (await Guest()).JoinRoom(room[0].Session.Code));
                Assert.AreEqual("full", error.Code);
                Assert.IsFalse(string.IsNullOrEmpty(error.Message));
                Assert.AreEqual(2, room[0].Session.Players.Count);
            });
        }

        [UnityTest]
        public IEnumerator Kick_TheKickedPlayerIsClosedWithTheReason_TheOthersStay()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                await a.Session.Kick(b.Session.Me.Id, "afk");
                await P2PTestRun.Until(() => b.ClosedReason != null, "the kicked player is closed");
                Assert.AreEqual("kicked", b.ClosedReason);
                Assert.AreEqual("afk", b.ClosedDetail);
                Assert.IsTrue(b.Session.IsClosed);
                await P2PTestRun.Until(() => a.Session.Players.Count == 2 && c.Session.Players.Count == 2, "the others see two players");
                Assert.IsFalse(a.Session.Players.Any(p => p.Id == b.Session.Me.Id));
                c.Session.Send("still", 1);
                await P2PTestRun.Until(() => a.Messages.Contains("still|1|" + c.Session.Me.Id), "the session goes on");
                Assert.IsNull(c.ClosedReason);
                Assert.Throws<ArgumentException>(() => a.Session.Kick(a.Session.Me.Id), "the host cannot kick itself");
            });
        }

        [UnityTest]
        public IEnumerator End_WithResults_ClosesEveryoneWithEnded()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                await P2PTestRun.Until(() => a.Session.Round != null && a.Session.Round.GameRoundIds.Count == 3, "the round");
                await a.Session.End(new List<GameFuseP2PResult>
                {
                    new GameFuseP2PResult(a.Session.Me.Id, score: 7, place: 1),
                    new GameFuseP2PResult(b.Session.Me.Id, score: 3, place: 2, metadata: Map("hits", 2)),
                    new GameFuseP2PResult(c.Session.Me.Id, place: 3),
                }, Map("map", "x"));
                foreach (var r in new[] { a, b, c })
                {
                    await P2PTestRun.Until(() => r.ClosedReason != null, "everyone is closed");
                    Assert.AreEqual("ended", r.ClosedReason);
                }
                // nothing is sent or thrown after the end
                b.Session.Send("late", 1);
                a.Session.SetState(Map("late", true));
                await a.Session.End();
            });
        }

        [UnityTest]
        public IEnumerator TheHostLeaves_AnotherPlayerBecomesHost_AndTheStateIsKept()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                a.Session.SetState(Map("score", Map("red", 1), "turn", 4));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == Sorted(a.Session.State) && Sorted(c.Session.State) == Sorted(a.Session.State), "the clients have the state");
                var before = Sorted(a.Session.State);

                a.Session.Leave();
                await P2PTestRun.Until(() => a.ClosedReason == "left", "the old host is closed with left");
                await P2PTestRun.Until(() => b.Session.IsHost, "the next seat is the host");
                Assert.AreEqual(before, Sorted(b.Session.State), "the new host kept its copy of the state");
                await P2PTestRun.Until(() => b.Hosts.Last() == b.Session.Me.Id + "|True", "the new host's host event");
                Assert.IsTrue(b.IsHostAtHostEvent.Last(), "IsHost flips before the host event");
                await P2PTestRun.Until(() => c.Hosts.Last() == b.Session.Me.Id + "|False", "the other client's host event");
                Assert.AreEqual(b.Session.Me.Id, c.Session.Host.Id);
                Assert.IsFalse(c.Session.IsHost);

                await P2PTestRun.Until(() => b.Session.Players.Count == 2 && b.Session.Players.All(p => p.Connected)
                    && c.Session.Players.Count == 2 && c.Session.Players.All(p => p.Connected), "both see the two players left, connected");
                await P2PTestRun.Until(() => !c.Session.IsReconnecting, "the other client is connected to the new host");
                await P2PTestRun.Until(() => Sorted(c.Session.State) == before, "the other client has the new host's state");
                if (Direct)
                {
                    Assert.AreEqual(1, c.Reconnecting, "direct: the client lost the old host");
                    Assert.AreEqual(1, c.Reconnected, "and is connected to the new one");
                }

                // the new host carries on: changes the state, gets messages, sends them
                b.Session.UpdateState(Map("turn", 5));
                await P2PTestRun.Until(() => Sorted(c.Session.State) == "{\"score\":{\"red\":1},\"turn\":5}", "the client follows the new host's state");
                c.Session.Send("ping", 1);
                await P2PTestRun.Until(() => b.Messages.Contains("ping|1|" + c.Session.Me.Id), "the new host gets messages");
                b.Session.Broadcast("pong", 2);
                await P2PTestRun.Until(() => c.Messages.Contains("pong|2|" + b.Session.Me.Id), "the new host's messages arrive");
                Assert.IsNull(b.ClosedReason);
                Assert.IsNull(c.ClosedReason);
            });
        }

        [UnityTest]
        public IEnumerator TheHostVanishes_TheOthersRecoverWithANewHost()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                a.Session.SetState(Map("lap", 3));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == "{\"lap\":3}" && Sorted(c.Session.State) == "{\"lap\":3}", "the clients have the state");

                a.Session.Vanish(); // no leave, no goodbye: as a game that was killed
                sessions.Remove(a.Session);
                await P2PTestRun.Until(() => b.Session.IsHost, "the next seat becomes the host", 30);
                await P2PTestRun.Until(() => c.Session.Host != null && c.Session.Host.Id == b.Session.Me.Id, "the other client follows", 30);
                Assert.AreEqual("{\"lap\":3}", Sorted(b.Session.State), "the state is kept");
                b.Session.UpdateState(Map("lap", 4));
                await P2PTestRun.Until(() => Sorted(c.Session.State) == "{\"lap\":4}", "the client follows the new host's state", 30);
                c.Session.Send("ping", 1);
                await P2PTestRun.Until(() => b.Messages.Contains("ping|1|" + c.Session.Me.Id), "messages reach the new host");
                await P2PTestRun.Until(() => !b.Session.IsReconnecting && !c.Session.IsReconnecting, "nobody is reconnecting");
                if (Direct)
                {
                    Assert.AreEqual(1, b.Reconnecting);
                    Assert.AreEqual(1, b.Reconnected);
                    Assert.AreEqual(1, c.Reconnecting);
                    Assert.AreEqual(1, c.Reconnected);
                }
                // the vanished host goes from the list (direct: removed by GameFuse; relay: when its seat is given up)
                await P2PTestRun.Until(() => b.Session.Players.Count(p => p.Connected) == 2 && c.Session.Players.Count(p => p.Connected) == 2, "two connected players");
                Assert.IsNull(b.ClosedReason);
                Assert.IsNull(c.ClosedReason);
            });
        }

        [UnityTest]
        public IEnumerator JoinErrorsCarryACode()
        {
            return P2PTestRun.Async(async () =>
            {
                var notFound = await P2PTestRun.Throws<GameFuseMultiplayerException>(async () => await (await Guest()).JoinRoom("ZZZZZZ"));
                Assert.AreEqual("not_found", notFound.Code);
                Assert.IsFalse(string.IsNullOrEmpty(notFound.Message));

                // a full session
                var room = await Room(2, 2);
                var full = await P2PTestRun.Throws<GameFuseMultiplayerException>(async () => await (await Guest()).JoinRoom(room[0].Session.Code));
                Assert.AreEqual("full", full.Code);

                // not signed in
                var unsigned = NewClient();
                var noSignIn = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => unsigned.CreateRoom());
                StringAssert.Contains("Sign in", noSignIn.Message);

                // a game set up for room code on servers
                var servers = await Guest(o => { o.GameId = P2PTestStack.ServersGameId; o.GameToken = P2PTestStack.ServersGameToken; });
                var wrong = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => servers.JoinQueue("1v1"));
                Assert.AreEqual("wrong_setup", wrong.Code);

                // too many players for a direct session: GameFuse says so
                if (Direct)
                {
                    var tooMany = await P2PTestRun.Throws<ArgumentException>(async () => await (await Guest()).CreateRoom(maxPlayers: 17));
                    StringAssert.Contains("2 to 16", tooMany.Message);
                }
                else
                {
                    var tooMany = await P2PTestRun.Throws<ArgumentException>(async () => await (await Guest()).JoinQueue("big", maxPlayers: 33));
                    StringAssert.Contains("2 to 32", tooMany.Message);
                }
                Assert.Throws<ArgumentException>(() => { var ignored = unsigned.CreateRoom(maxPlayers: 1); });
            });
        }

        [UnityTest]
        public IEnumerator LeaveQueue_ClosesTheWaitingSessionWithLeft()
        {
            return P2PTestRun.Async(async () =>
            {
                var p2p = await Guest();
                var a = Record(await p2p.JoinQueue("alone-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                Assert.IsTrue(a.Session.IsHost);
                p2p.LeaveQueue();
                await P2PTestRun.Until(() => a.ClosedReason != null, "the waiting session closes");
                Assert.AreEqual("left", a.ClosedReason);
            });
        }

        [UnityTest]
        public IEnumerator LeaveQueue_WhileJoinQueueHasNotAnswered_ThrowsCancelled()
        {
            return P2PTestRun.Async(async () =>
            {
                var p2p = await Guest();
                var joining = p2p.JoinQueue("gone-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                p2p.LeaveQueue();
                var error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => joining);
                Assert.AreEqual("cancelled", error.Code);

                // the same client can join again afterwards
                var a = Record(await p2p.JoinQueue("again-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                Assert.IsTrue(a.Session.IsHost);
                Assert.IsFalse(a.Session.IsClosed);
            });
        }

        [UnityTest]
        public IEnumerator ACloseBeforeAListenerIsKeptForTheFirstOne()
        {
            return P2PTestRun.Async(async () =>
            {
                var a = await (await Guest()).CreateRoom(maxPlayers: 2);
                a.Leave();
                await P2PTestRun.Wait(200);
                string reason = null;
                a.OnClosed((why, detail) => reason = why);
                Assert.AreEqual("left", reason);
            });
        }

        [UnityTest]
        public IEnumerator Direct_AQueueSessionNobodyJoinsClosesWithNoMatch()
        {
            if (!Direct) Assert.Ignore("With relay the multiplayer server closes the room, after 180 seconds; there is no option to shorten that.");
            return P2PTestRun.Async(async () =>
            {
                var a = Record(await (await Guest(o => o.QueueWaitSeconds = 2)).JoinQueue("nobody-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                await P2PTestRun.Until(() => a.ClosedReason != null, "the session closes", 10);
                Assert.AreEqual("no_match", a.ClosedReason);
                StringAssert.Contains("2 seconds", a.ClosedDetail);
            });
        }

        [UnityTest]
        public IEnumerator Direct_WithoutPeerConnectionsTheJoinSaysToAddThePackage()
        {
            if (!Direct) Assert.Ignore("Relay needs no peer connections.");
            return P2PTestRun.Async(async () =>
            {
                var options = new GameFuseP2POptions
                {
                    GameId = P2PTestStack.DirectGameId, GameToken = P2PTestStack.DirectGameToken, ApiUrl = P2PTestStack.ApiUrl,
                    Http = new GameFuseP2PUnityHttp(), Delay = GameFuseP2PUnityTime.Delay, // no PeerFactory: as when com.unity.webrtc is not installed
                };
                var p2p = new GameFuseP2PMultiplayer(options);
                await p2p.SignInAsGuest();
                var error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => p2p.CreateRoom());
                Assert.AreEqual("no_direct", error.Code);
                StringAssert.Contains("com.unity.webrtc", error.Message);
                if (!GameFuseP2PMultiplayerUnity.CanConnectDirectly)
                {
                    // this project has no com.unity.webrtc: the client GameFuseP2PMultiplayerUnity sets up says the same
                    var unity = await Guest();
                    error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => unity.JoinQueue("1v1"));
                    Assert.AreEqual("no_direct", error.Code);
                    StringAssert.Contains("com.unity.webrtc", error.Message);
                }
            });
        }

        [UnityTest]
        public IEnumerator Direct_ConnectsWithTheStunServersGameFuseGives()
        {
            if (!Direct) Assert.Ignore("Relay uses no STUN servers.");
            return P2PTestRun.Async(async () =>
            {
                var a = Record(await (await Guest(o => o.IceServers = null)).CreateRoom());
                var b = Record(await (await Guest(o => o.IceServers = null)).JoinRoom(a.Session.Code));
                b.Session.Send("hi", 1);
                await P2PTestRun.Until(() => a.Messages.Count == 1, "a message over a connection made with the STUN list");
            });
        }

        [UnityTest]
        public IEnumerator AClientWhoseConnectionDropsGetsBack_AndGetsTheWholeState()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                a.Session.SetState(Map("n", 1));
                await P2PTestRun.Until(() => Sorted(c.Session.State) == "{\"n\":1}", "the state");
                c.Session.DropConnections(); // no goodbye; the host is still there
                await P2PTestRun.Until(() => c.Reconnecting == 1, "the client says reconnecting");
                Assert.IsTrue(c.Session.IsReconnecting);
                c.Session.Send("dropped", 1); // not sent while the connection is down
                a.Session.UpdateState(Map("n", 2)); // missed by the client while it is away
                await P2PTestRun.Until(() => c.Reconnected == 1, "the client is back", 30);
                Assert.AreEqual(a.Session.Me.Id, c.Session.Host.Id, "the host did not change");
                Assert.IsTrue(a.Session.IsHost);
                await P2PTestRun.Until(() => Sorted(c.Session.State) == "{\"n\":2}", "the whole state follows a reconnect");
                await P2PTestRun.Until(() => a.Session.Players.Count == 3 && a.Session.Players.All(p => p.Connected), "the host sees the client connected again");
                c.Session.Send("back", 1);
                await P2PTestRun.Until(() => a.Messages.Contains("back|1|" + c.Session.Me.Id), "messages flow again");
                Assert.IsFalse(a.Messages.Any(m => m.StartsWith("dropped|")));
                Assert.IsNull(b.ClosedReason);
                Assert.AreEqual(0, b.Reconnecting);
            });
        }

        [UnityTest]
        public IEnumerator TheHostsConnectionDrops_EveryoneEndsUpWithOneHostAndTheSameState()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                a.Session.SetState(Map("n", 1));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == "{\"n\":1}" && Sorted(c.Session.State) == "{\"n\":1}", "the state");
                a.Session.DropConnections(); // the host's game is still running, but nobody can reach it for a moment

                // The other two report it and the next seat takes over; the old host comes back as a client.
                await P2PTestRun.Until(() => b.Session.IsHost && !a.Session.IsHost, "the next seat is the host and the old host is a client", 30);
                foreach (var r in new[] { a, b, c })
                {
                    await P2PTestRun.Until(() => r.Session.Host != null && r.Session.Host.Id == b.Session.Me.Id && !r.Session.IsReconnecting, "everyone has the same host", 30);
                    await P2PTestRun.Until(() => r.Session.Players.Count == 3 && r.Session.Players.All(p => p.Connected), "everyone sees three connected players", 30);
                }
                b.Session.UpdateState(Map("m", 2));
                foreach (var r in new[] { a, b, c })
                {
                    await P2PTestRun.Until(() => Sorted(r.Session.State) == "{\"m\":2,\"n\":1}", "everyone has the new host's state");
                }
                Assert.AreEqual("not_host", Assert.Throws<GameFuseMultiplayerException>(() => a.Session.SetState(Map("x", 1))).Code);
                a.Session.Send("hello", 1);
                await P2PTestRun.Until(() => b.Messages.Contains("hello|1|" + a.Session.Me.Id), "the old host's messages reach the new host");
                Assert.IsNull(a.ClosedReason);
                Assert.IsNull(b.ClosedReason);
                Assert.IsNull(c.ClosedReason);
            });
        }

        // No sync call from any of these sessions for this long.
        private static async Task NoSyncCalls(int milliseconds, string what, params SessionRecorder[] who)
        {
            var before = who.Select(r => r.Session.SyncCalls).ToArray();
            await P2PTestRun.Wait(milliseconds);
            Assert.AreEqual(before, who.Select(r => r.Session.SyncCalls).ToArray(), what);
        }

        // The calls that were on their way have been answered: the count stays the same for a second.
        private static async Task SyncCallsStop(params SessionRecorder[] who)
        {
            int same = 0;
            var last = who.Select(r => r.Session.SyncCalls).ToArray();
            float limit = UnityEngine.Time.realtimeSinceStartup + 15;
            while (same < 10)
            {
                await P2PTestRun.Wait(100);
                var now = who.Select(r => r.Session.SyncCalls).ToArray();
                same = now.SequenceEqual(last) ? same + 1 : 0;
                last = now;
                if (UnityEngine.Time.realtimeSinceStartup > limit) Assert.Fail("The sync calls did not stop: " + string.Join(",", now));
            }
        }

        [UnityTest]
        public IEnumerator Direct_ConnectedPlayersOfALockedFullSessionDoNotCallGameFuse()
        {
            if (!Direct) Assert.Ignore("With relay there is no sync call at all.");
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 3); // one seat free: the session still takes players
                SessionRecorder a = room[0], b = room[1];
                var c = Record(await (await Guest()).JoinRoom(a.Session.Code)); // full now, which locks it
                foreach (var r in new[] { a, b, c })
                {
                    await P2PTestRun.Until(() => r.Session.Players.Count == 3 && r.Session.Players.All(p => p.Connected), "three connected players");
                }
                await SyncCallsStop(a, b, c);
                await NoSyncCalls(4000, "full (so locked) and everyone connected: nobody calls GameFuse", a, b, c);

                // and the session works all the same
                b.Session.Send("still", 1);
                await P2PTestRun.Until(() => a.Messages.Contains("still|1|" + b.Session.Me.Id), "messages need no GameFuse");
                a.Session.SetState(Map("n", 1));
                await P2PTestRun.Until(() => Sorted(c.Session.State) == "{\"n\":1}", "nor does the state");
                Assert.IsNull(a.ClosedReason);
                Assert.IsNull(b.ClosedReason);
            }, 120);
        }

        [UnityTest]
        public IEnumerator Direct_WhileTheSessionTakesPlayersTheHostCallsGameFuse_AConnectedClientDoesNot_AndLockStopsTheHost()
        {
            if (!Direct) Assert.Ignore("With relay there is no sync call at all.");
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 3); // one seat free
                SessionRecorder a = room[0], b = room[1];
                await SyncCallsStop(b);
                int open = a.Session.SyncCalls;
                await NoSyncCalls(3000, "a connected client makes no sync calls", b);
                Assert.Greater(a.Session.SyncCalls, open + 2, "the host of a session that still takes players keeps calling");

                await a.Session.Lock();
                await SyncCallsStop(a, b);
                await NoSyncCalls(4000, "locked and everyone connected: nobody calls GameFuse", a, b);
            }, 120);
        }

        [UnityTest]
        public IEnumerator Direct_TheHostCallsGameFuseAgainWhenAClientDrops_AndTheClientGetsBack()
        {
            if (!Direct) Assert.Ignore("With relay there is no sync call at all.");
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(3, 3);
                SessionRecorder a = room[0], b = room[1], c = room[2];
                await a.Session.Lock();
                await SyncCallsStop(a, b, c);
                await NoSyncCalls(1500, "quiet before the drop", a, b, c);
                int hostCalls = a.Session.SyncCalls, otherCalls = b.Session.SyncCalls;

                c.Session.DropConnections(); // no goodbye
                await P2PTestRun.Until(() => c.Reconnected == 1, "the client is back", 30);
                Assert.Greater(a.Session.SyncCalls, hostCalls, "the host called GameFuse again: that is how the client's new offer reached it");
                await P2PTestRun.Until(() => a.Session.Players.Count == 3 && a.Session.Players.All(p => p.Connected), "the host sees everyone connected again");
                c.Session.Send("back", 1);
                await P2PTestRun.Until(() => a.Messages.Contains("back|1|" + c.Session.Me.Id), "messages flow again");

                await SyncCallsStop(a, b, c);
                await NoSyncCalls(3000, "and when everyone is back, the calls stop again", a, b, c);
                Assert.AreEqual(otherCalls, b.Session.SyncCalls, "the client that stayed connected never called");
                Assert.AreEqual(a.Session.Me.Id, c.Session.Host.Id, "the host did not change");
            }, 120);
        }

        [UnityTest]
        public IEnumerator Direct_APlayerWhoCannotConnectIsToldToTheHostOnce_AndAgainOnlyAfterTheyConnectedAndGotStuckAgain()
        {
            if (!Direct) Assert.Ignore("With relay there are no direct connections that can fail.");
            return P2PTestRun.Async(async () =>
            {
                // b's connections are stuck: it is in the room and calls GameFuse, but no connection to the host opens
                var stuck = new StuckPeerFactory(GameFuseP2PMultiplayerUnity.UnityOptions(new GameFuseP2POptions { GameId = P2PTestStack.DirectGameId }).PeerFactory);
                var a = Record(await (await Guest()).CreateRoom(maxPlayers: 3));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var b = Record(await (await Guest(o => { o.PeerFactory = stuck; o.ConnectTries = 1000; o.ReconnectSeconds = 300; })).JoinRoom(a.Session.Code));
                var c = Record(await (await Guest()).JoinRoom(a.Session.Code));
                long bId = b.Session.Me.Id, cId = c.Session.Me.Id;
                await P2PTestRun.Until(() => a.Session.Players.Count == 3 && a.Session.Players.Single(p => p.Id == cId).Connected, "the host sees c connected");
                Assert.IsFalse(a.Session.Players.Single(p => p.Id == bId).Connected);
                Assert.AreEqual(0, a.ConnectFailed.Count, "not before the 20 seconds are over");

                await P2PTestRun.Until(() => a.ConnectFailed.Count > 0, "the host is told that b could not connect", 40);
                Assert.GreaterOrEqual(clock.ElapsedMilliseconds, 20000, "after 20 seconds, not sooner");
                Assert.AreEqual(bId, a.ConnectFailed[0].Id);
                Assert.AreEqual(b.Session.Me.Name, a.ConnectFailed[0].Name);
                Assert.AreEqual(1, a.ConnectFailed[0].Seat);
                Assert.IsFalse(a.ConnectFailed[0].Connected);
                Assert.AreEqual(System.Threading.Thread.CurrentThread.ManagedThreadId, a.ConnectFailedThreads[0], "the event runs on the main thread");

                await P2PTestRun.Wait(4000); // b is still stuck, and the host still calls GameFuse
                Assert.AreEqual(1, a.ConnectFailed.Count, "once for a player, not on every call");
                Assert.IsFalse(a.Session.IsClosed);
                Assert.IsNull(b.ClosedReason, "the player who cannot connect is still in the session");

                // b connects after all: nothing more is told
                stuck.Stuck = false;
                stuck.Release();
                await P2PTestRun.Until(() => a.Session.Players.All(p => p.Connected), "b connects", 30);
                Assert.AreEqual(1, a.ConnectFailed.Count);

                // b connected and then gets stuck again: the host is told once more, after another 20 seconds
                stuck.Stuck = true;
                clock.Restart();
                b.Session.DropConnections();
                await P2PTestRun.Until(() => a.ConnectFailed.Count > 1, "the host is told again", 40);
                Assert.GreaterOrEqual(clock.ElapsedMilliseconds, 20000);
                Assert.AreEqual(bId, a.ConnectFailed[1].Id);
                await P2PTestRun.Wait(2000);
                Assert.AreEqual(2, a.ConnectFailed.Count);

                Assert.IsTrue(a.Session.IsHost, "the host did not change");
                Assert.AreEqual(0, b.ConnectFailed.Count, "clients are never told");
                Assert.AreEqual(0, c.ConnectFailed.Count);
                Assert.IsTrue(a.ConnectFailed.All(p => p.Id == bId), "never for c, who connected in time, nor for the host itself");
            }, 150);
        }

        [UnityTest]
        public IEnumerator PlayersWhoConnectAreNeverToldAsConnectFailed()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 3); // one seat free, so a direct host keeps calling GameFuse
                SessionRecorder a = room[0], b = room[1];
                await P2PTestRun.Wait(23000); // longer than the 20 seconds
                Assert.AreEqual(0, a.ConnectFailed.Count, "the host: everyone connected in time (and with relay the event never fires)");
                Assert.AreEqual(0, b.ConnectFailed.Count, "a client is never told");
                Assert.IsTrue(a.Session.Players.All(p => p.Connected));
            });
        }

        [UnityTest]
        public IEnumerator Direct_ARoundMadeLaterReachesAConnectedClientFromTheHost()
        {
            if (!Direct) Assert.Ignore("With relay the room tells the round.");
            return P2PTestRun.Async(async () =>
            {
                var a = Record(await (await Guest()).CreateRoom(maxPlayers: 3));
                var b = Record(await (await Guest()).JoinRoom(a.Session.Code));
                await P2PTestRun.Until(() => b.Session.Players.Count == 2 && b.Session.Players.All(p => p.Connected), "two connected players");
                await P2PTestRun.Until(() => b.Session.Round != null && b.Session.Round.GameRoundIds.Count == 2, "the round of two");
                await SyncCallsStop(b);
                int calls = b.Session.SyncCalls;

                var c = Record(await (await Guest()).JoinRoom(a.Session.Code));
                await P2PTestRun.Until(() => b.Session.Round.GameRoundIds.Count == 3, "the connected client has the late player's game round");
                Assert.AreEqual(calls, b.Session.SyncCalls, "and it came from the host, not from a call to GameFuse");
                Assert.IsTrue(b.Session.Round.GameRoundIds.ContainsKey(c.Session.Me.Id));
                Assert.AreEqual(a.Session.Round.MultiplayerGameRoundId, b.Session.Round.MultiplayerGameRoundId);
                Assert.GreaterOrEqual(b.Rounds.Count, 2, "the round event fired again");
            });
        }

        [UnityTest]
        public IEnumerator AClientThatMissedAChangeAsksForTheWholeState()
        {
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 2);
                SessionRecorder a = room[0], b = room[1];
                a.Session.SetState(Map("n", 1));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == "{\"n\":1}", "the state");
                a.Session.MissOneChangeForTests(); // as if one change never arrived
                a.Session.UpdateState(Map("n", 2, "m", 1));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == "{\"m\":1,\"n\":2}", "the client asked for the whole state and got it");
                Assert.IsTrue(b.States.Last().EndsWith("|null"), "it came as a whole state");
                a.Session.UpdateState(Map("n", 3));
                await P2PTestRun.Until(() => Sorted(b.Session.State) == "{\"m\":1,\"n\":3}", "and the changes after it apply again");
            });
        }

        [UnityTest]
        public IEnumerator Direct_EndThatGameFuseRefusesFails_AndTheSessionStaysOpen()
        {
            if (!Direct) Assert.Ignore("With relay the room ends the session; there is no call that can be refused.");
            return P2PTestRun.Async(async () =>
            {
                var room = await Room(2, 2);
                SessionRecorder a = room[0], b = room[1];
                var big = new string('x', 40 * 1024);
                var error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => a.Session.End(null, Map("one", big, "two", big))); // over GameFuse's 64 KB
                Assert.AreEqual(422, error.Status);
                StringAssert.Contains("64 KB", error.Message);
                await P2PTestRun.Wait(800);
                Assert.IsFalse(a.Session.IsClosed, "the host's session stays open");
                Assert.IsNull(b.ClosedReason, "nobody was told it ended");
                b.Session.Send("still", 1);
                await P2PTestRun.Until(() => a.Messages.Contains("still|1|" + b.Session.Me.Id), "the session goes on");

                await a.Session.End();
                await P2PTestRun.Until(() => a.ClosedReason == "ended" && b.ClosedReason == "ended", "a second End that works ends it");
            });
        }

        [UnityTest]
        public IEnumerator Direct_AGameOverItsPlanGetsPlanLimit()
        {
            if (!Direct) Assert.Ignore("The test stack sets the allowance of the direct game only.");
            return P2PTestRun.Async(async () =>
            {
                var p2p = await Guest();
                var http = new GameFuseP2PUnityHttp();
                var headers = new Dictionary<string, string> { { "authentication-token", p2p.Token } };
                await http.Send("POST", P2PTestStack.ApiUrl + "/api/v3/p2p/test/allowance", "{\"allowed\":0}", headers);
                try
                {
                    var error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => p2p.CreateRoom());
                    Assert.AreEqual("plan_limit", error.Code);
                    Assert.AreEqual(402, error.Status);
                    StringAssert.Contains("plan", error.Message);
                    error = await P2PTestRun.Throws<GameFuseMultiplayerException>(() => p2p.JoinQueue("1v1"));
                    Assert.AreEqual("plan_limit", error.Code);
                }
                finally
                {
                    await http.Send("POST", P2PTestStack.ApiUrl + "/api/v3/p2p/test/allowance", "{\"allowed\":100000}", headers);
                }
                var session = Record(await p2p.CreateRoom());
                Assert.IsFalse(session.Session.IsClosed, "with the allowance back, the same client gets in");
            });
        }
    }

    /// <summary>The merge patch rules on their own (no network).</summary>
    public class P2PMergePatchTests
    {
        private static object Json(string text)
        {
            return GameFuseMultiplayerJson.Parse(text);
        }

        [TestCase("{\"a\":\"b\"}", "{\"a\":\"c\"}", "{\"a\":\"c\"}")]
        [TestCase("{\"a\":\"b\"}", "{\"b\":\"c\"}", "{\"a\":\"b\",\"b\":\"c\"}")]
        [TestCase("{\"a\":\"b\"}", "{\"a\":null}", "{}")]
        [TestCase("{\"a\":\"b\",\"b\":\"c\"}", "{\"a\":null}", "{\"b\":\"c\"}")]
        [TestCase("{\"a\":[\"b\"]}", "{\"a\":\"c\"}", "{\"a\":\"c\"}")]
        [TestCase("{\"a\":\"c\"}", "{\"a\":[\"b\"]}", "{\"a\":[\"b\"]}")]
        [TestCase("{\"a\":{\"b\":\"c\"}}", "{\"a\":{\"b\":\"d\",\"c\":null}}", "{\"a\":{\"b\":\"d\"}}")]
        [TestCase("{\"a\":[{\"b\":\"c\"}]}", "{\"a\":[1]}", "{\"a\":[1]}")]
        [TestCase("[\"a\",\"b\"]", "[\"c\",\"d\"]", "[\"c\",\"d\"]")]
        [TestCase("{\"a\":\"b\"}", "[\"c\"]", "[\"c\"]")]
        [TestCase("{\"a\":\"foo\"}", "null", "null")]
        [TestCase("{\"a\":\"foo\"}", "\"bar\"", "\"bar\"")]
        [TestCase("{\"e\":null}", "{\"a\":1}", "{\"a\":1,\"e\":null}")]
        [TestCase("[1,2]", "{\"a\":\"b\",\"c\":null}", "{\"a\":\"b\"}")]
        [TestCase("{}", "{\"a\":{\"bb\":{\"ccc\":null}}}", "{\"a\":{\"bb\":{}}}")]
        public void TheExamplesOfRfc7396(string target, string patch, string expected)
        {
            Assert.AreEqual(expected, P2PTests.Sorted(GameFuseP2PMergePatch.Apply(Json(target), Json(patch))));
        }

        [Test]
        public void TheTargetIsNotChanged()
        {
            var target = Json("{\"a\":{\"b\":1},\"keep\":{\"x\":1}}");
            var result = GameFuseP2PMergePatch.Apply(target, Json("{\"a\":{\"b\":2}}")) as IDictionary<string, object>;
            Assert.AreEqual("{\"a\":{\"b\":1},\"keep\":{\"x\":1}}", P2PTests.Sorted(target));
            Assert.AreEqual("{\"a\":{\"b\":2},\"keep\":{\"x\":1}}", P2PTests.Sorted(result));
        }
    }
}
