using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace GameFuse.Tests
{
    /// <summary>A Unity player and a JavaScript player (the GameFuse JavaScript SDK in Node, with
    /// node-datachannel) in the same queue session, connected directly: messages and state both
    /// ways, once with each of them as the host.
    ///
    /// Needs com.unity.webrtc in the project, and two more settings (run-p2p-unity-tests.sh sets
    /// them when it finds the game-fuse-js repository next to this one):
    ///   GAMEFUSE_JS_P2P_SDK     the path of game-fuse-js/V3/gameFuseP2PMultiplayer.js (with node-datachannel installed there)
    ///   GAMEFUSE_P2P_NODE_PLAYER  the path of Tests~/p2p-interop-node-player.mjs</summary>
    public class P2PInteropTests
    {
        private GameFuseP2PMultiplayer p2p;
        private GameFuseP2PSession session;
        private Process node;
        private readonly List<IDictionary<string, object>> nodeEvents = new List<IDictionary<string, object>>();
        private readonly List<string> nodeErrors = new List<string>();

        [SetUp]
        public void Check()
        {
            if (!GameFuseP2PMultiplayerUnity.CanConnectDirectly) Assert.Ignore("This project has no com.unity.webrtc package.");
            var sdk = Environment.GetEnvironmentVariable("GAMEFUSE_JS_P2P_SDK");
            var player = Environment.GetEnvironmentVariable("GAMEFUSE_P2P_NODE_PLAYER");
            if (string.IsNullOrEmpty(sdk) || !File.Exists(sdk) || string.IsNullOrEmpty(player) || !File.Exists(player))
            {
                Assert.Ignore("Set GAMEFUSE_JS_P2P_SDK and GAMEFUSE_P2P_NODE_PLAYER to run the Unity and JavaScript test.");
            }
        }

        [TearDown]
        public void Stop()
        {
            if (session != null) session.Leave();
            session = null;
            if (p2p != null)
            {
                p2p.DispatchEvents();
                GameFuseMultiplayerDispatcher.Unregister(p2p);
            }
            p2p = null;
            if (node != null)
            {
                try { node.StandardInput.Close(); } catch (Exception) { }
                try { if (!node.WaitForExit(3000)) node.Kill(); } catch (Exception) { }
                node.Dispose();
                node = null;
            }
        }

        private async Task<GameFuseP2PMultiplayer> Guest()
        {
            p2p = new GameFuseP2PMultiplayer(GameFuseP2PMultiplayerUnity.UnityOptions(new GameFuseP2POptions
            {
                GameId = P2PTestStack.DirectGameId, GameToken = P2PTestStack.DirectGameToken, ApiUrl = P2PTestStack.ApiUrl,
                Storage = new GameFuseMemoryStorage(),
                IceServers = new List<GameFuseP2PIceServer>(), // this machine only
                SyncFastMs = 250, SyncOpenMs = 400,
            }));
            GameFuseMultiplayerDispatcher.Register(p2p);
            await p2p.SignInAsGuest();
            return p2p;
        }

        private void StartNode(string queue)
        {
            var sdk = Environment.GetEnvironmentVariable("GAMEFUSE_JS_P2P_SDK");
            lock (nodeEvents) nodeEvents.Clear();
            lock (nodeErrors) nodeErrors.Clear();
            node = Process.Start(new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("NODE") ?? "node",
                Arguments = string.Join(" ", new[] { Environment.GetEnvironmentVariable("GAMEFUSE_P2P_NODE_PLAYER"), sdk, P2PTestStack.ApiUrl, P2PTestStack.DirectGameId, P2PTestStack.DirectGameToken, queue }.Select(a => "\"" + a + "\"")),
                WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(sdk)),
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            });
            node.OutputDataReceived += (sender, e) =>
            {
                if (e.Data == null || !e.Data.StartsWith("GFI ")) return;
                var parsed = GameFuseMultiplayerJson.Parse(e.Data.Substring(4)) as IDictionary<string, object>;
                if (parsed != null) lock (nodeEvents) nodeEvents.Add(parsed);
            };
            node.ErrorDataReceived += (sender, e) => { if (e.Data != null) lock (nodeErrors) nodeErrors.Add(e.Data); };
            node.BeginOutputReadLine();
            node.BeginErrorReadLine();
        }

        /// <summary>The JavaScript player's events of one kind, as sorted JSON.</summary>
        private List<string> Node(string ev)
        {
            lock (nodeEvents) return nodeEvents.Where(e => (string)e["ev"] == ev).Select(e => P2PTests.Sorted(e)).ToList();
        }

        private IDictionary<string, object> NodeFirst(string ev)
        {
            lock (nodeEvents) return nodeEvents.FirstOrDefault(e => (string)e["ev"] == ev);
        }

        private Task UntilNode(Func<bool> condition, string what)
        {
            return P2PTestRun.Until(() =>
            {
                if (node.HasExited && !condition()) lock (nodeErrors) Assert.Fail("The JavaScript player stopped while waiting for: " + what + "\n" + string.Join("\n", nodeErrors));
                return condition();
            }, what, 30);
        }

        private static Dictionary<string, object> Map(params object[] keysAndValues)
        {
            var map = new Dictionary<string, object>();
            for (int i = 0; i < keysAndValues.Length; i += 2) map[(string)keysAndValues[i]] = keysAndValues[i + 1];
            return map;
        }

        [UnityTest]
        public IEnumerator UnityIsTheHost_AJavaScriptPlayerJoins_MessagesAndStateGoBothWays()
        {
            return P2PTestRun.Async(async () =>
            {
                var queue = "mix-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                session = await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("from", "unity"));
                var unity = new SessionRecorder(session);
                Assert.IsTrue(session.IsHost);
                session.SetState(Map("score", Map("unity", 1), "phase", "warmup")); // before the other player is in

                StartNode(queue);
                await UntilNode(() => NodeFirst("joined") != null, "the JavaScript player is in");
                var joined = NodeFirst("joined");
                Assert.AreEqual(session.Code, joined["code"], "the JavaScript player is in the Unity player's session");
                Assert.AreEqual(false, joined["isHost"]);
                Assert.AreEqual("direct", joined["transport"]);
                long nodeId = Convert.ToInt64(joined["me"]);
                await P2PTestRun.Until(() => session.Players.Count == 2 && session.Players.All(p => p.Connected), "the Unity host sees the JavaScript player connected", 30);
                Assert.AreEqual("node", session.Players[1].Options["from"]);

                // the late joiner gets the state as it is, and then the changes
                var first = "{\"ev\":\"state\",\"patch\":null,\"state\":{\"phase\":\"warmup\",\"score\":{\"unity\":1}}}";
                await UntilNode(() => Node("state").Contains(first), "the JavaScript player gets the whole state");
                session.UpdateState(Map("score", Map("node", 2), "phase", null, "list", new List<object> { 1L, "two" }));
                var second = "{\"ev\":\"state\",\"patch\":{\"list\":[1,\"two\"],\"phase\":null,\"score\":{\"node\":2}},\"state\":{\"list\":[1,\"two\"],\"score\":{\"node\":2,\"unity\":1}}}";
                await UntilNode(() => Node("state").Contains(second), "the JavaScript player gets the change");

                // the player list the JavaScript player has is the Unity host's
                await UntilNode(() => Node("players").Any(p => p.Contains("\"from\":\"unity\"") && p.Contains("\"from\":\"node\"") && !p.Contains("\"connected\":false")), "the JavaScript player sees both players connected");
                await UntilNode(() => Node("round").Count > 0, "the JavaScript player has the round");

                // what the JavaScript player sent before its connection was open
                await P2PTestRun.Until(() => unity.Messages.Contains("early|{\"n\":1}|" + nodeId), "the message the JavaScript player sent the moment it joined", 30);

                // Unity -> JavaScript -> Unity
                session.SendTo(nodeId, "ping", Map("x", 1.5, "s", "é✓"));
                await P2PTestRun.Until(() => unity.Messages.Contains("pong|{\"x\":1.5,\"s\":\"é✓\"}|" + nodeId), "SendTo reaches the JavaScript player and its sendTo comes back");
                session.Broadcast("up", 7);
                await P2PTestRun.Until(() => unity.Messages.Contains("upped|7|" + nodeId), "Broadcast reaches the JavaScript player and its send comes back");
                session.Broadcast("shout", new List<object> { 1L, null, true });
                await P2PTestRun.Until(() => unity.Messages.Contains("shouted|[1,null,true]|" + nodeId), "the JavaScript player's broadcast comes back");
                var ping = "{\"data\":{\"s\":\"é✓\",\"x\":1.5},\"ev\":\"message\",\"from\":" + session.Me.Id + ",\"type\":\"ping\"}";
                Assert.IsTrue(Node("message").Contains(ping), "the JavaScript player got " + string.Join(" ", Node("message")));

                await session.End(new List<GameFuseP2PResult> { new GameFuseP2PResult(session.Me.Id, score: 1, place: 2), new GameFuseP2PResult(nodeId, score: 2, place: 1) });
                await UntilNode(() => Node("closed").Count > 0, "the JavaScript player is closed");
                Assert.AreEqual("ended", NodeFirst("closed")["reason"]);
                await P2PTestRun.Until(() => unity.ClosedReason == "ended", "the Unity host is closed");
            });
        }

        [UnityTest]
        public IEnumerator JavaScriptIsTheHost_AUnityPlayerJoins_MessagesAndStateGoBothWays()
        {
            return P2PTestRun.Async(async () =>
            {
                var queue = "mix-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                StartNode(queue);
                await UntilNode(() => NodeFirst("joined") != null, "the JavaScript player is in");
                Assert.AreEqual(true, NodeFirst("joined")["isHost"]);
                long nodeId = Convert.ToInt64(NodeFirst("joined")["me"]);

                session = await (await Guest()).JoinQueue(queue, maxPlayers: 2, clientVersion: "1", options: Map("from", "unity"));
                var unity = new SessionRecorder(session);
                session.Send("first", 1); // sent before the connection to the host is open
                Assert.IsFalse(session.IsHost);
                Assert.AreEqual((string)NodeFirst("joined")["code"], session.Code);
                Assert.AreEqual(nodeId, session.Host.Id);
                await P2PTestRun.Until(() => session.Players.Count == 2 && session.Players.All(p => p.Connected), "the Unity client sees both players connected", 30);
                Assert.AreEqual("node", session.Players[0].Options["from"]);
                await UntilNode(() => Node("players").Any(p => p.Contains("\"from\":\"unity\"") && !p.Contains("\"connected\":false")), "the JavaScript host sees the Unity player connected");
                await UntilNode(() => Node("message").Any(m => m.Contains("\"type\":\"first\"") && m.Contains("\"from\":" + session.Me.Id)), "the message Unity sent the moment it joined");
                await P2PTestRun.Until(() => session.Round != null && session.Round.GameRoundIds.Count == 2, "the Unity client has the round");

                // the JavaScript host changes the state when asked; the Unity client follows
                session.Send("set", Map("score", Map("unity", 1), "phase", "warmup"));
                await P2PTestRun.Until(() => P2PTests.Sorted(session.State) == "{\"phase\":\"warmup\",\"score\":{\"unity\":1}}", "the whole state from the JavaScript host");
                session.Send("patch", Map("score", Map("node", 2), "phase", null, "list", new List<object> { 1L, "two" }));
                await P2PTestRun.Until(() => P2PTests.Sorted(session.State) == "{\"list\":[1,\"two\"],\"score\":{\"node\":2,\"unity\":1}}", "a change from the JavaScript host");
                Assert.AreEqual("{\"list\":[1,\"two\"],\"score\":{\"node\":2,\"unity\":1}}|{\"list\":[1,\"two\"],\"phase\":null,\"score\":{\"node\":2}}", unity.States.Last());

                // Unity -> JavaScript -> Unity
                session.Send("ping", Map("x", 1.5, "s", "é✓"));
                await P2PTestRun.Until(() => unity.Messages.Contains("pong|{\"x\":1.5,\"s\":\"é✓\"}|" + nodeId), "Send reaches the JavaScript host and its sendTo comes back");
                session.SendTo(nodeId, "shout", 3);
                await P2PTestRun.Until(() => unity.Messages.Contains("shouted|3|" + nodeId), "SendTo reaches the JavaScript host and its broadcast comes back");
                session.Broadcast("ping", "all");
                await P2PTestRun.Until(() => unity.Messages.Contains("pong|\"all\"|" + nodeId), "Broadcast reaches the JavaScript host");

                session.Send("end", new List<object> { Map("userId", session.Me.Id, "score", 5, "place", 1) });
                await P2PTestRun.Until(() => unity.ClosedReason != null, "the Unity client is closed");
                Assert.AreEqual("ended", unity.ClosedReason);
                Assert.IsNull(unity.ClosedDetail);
            });
        }
    }
}
