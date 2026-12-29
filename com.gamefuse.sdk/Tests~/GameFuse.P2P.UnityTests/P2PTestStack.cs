using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace GameFuse.Tests
{
    /// <summary>Starts the shared GameFuse multiplayer test stack (a fake GameFuse API and the real
    /// multiplayer host) from game-fuse-rails/multiplayer/scripts/test-stack.mjs, once for all the
    /// P2P tests, and stops it afterwards.
    ///
    /// The stack's games: one set to P2P Multiplayer (its room code is GameFuse's built-in one that
    /// only forwards messages) and one set to room code on servers.
    ///
    /// The multiplayer folder is GAMEFUSE_MULTIPLAYER_DIR (required). Ports: GF_TEST_RAILS_PORT (3221)
    /// and GF_TEST_HOST_PORT (2721). NODE: the node program, when it is not on the PATH.</summary>
    [SetUpFixture]
    public class P2PTestStack
    {
        public static string ApiUrl;
        public static string GameId, GameToken, ServersGameId, ServersGameToken;
        private static Process process;

        [OneTimeSetUp]
        public void Start()
        {
            var dir = Environment.GetEnvironmentVariable("GAMEFUSE_MULTIPLAYER_DIR");
            if (string.IsNullOrEmpty(dir)) throw new InvalidOperationException("Set GAMEFUSE_MULTIPLAYER_DIR to the game-fuse-rails/multiplayer folder.");
            var script = Path.Combine(dir, "scripts", "test-stack.mjs");
            if (!File.Exists(script)) throw new InvalidOperationException("Cannot find " + script + ".");
            var railsPort = Environment.GetEnvironmentVariable("GF_TEST_RAILS_PORT") ?? "3221";
            var hostPort = Environment.GetEnvironmentVariable("GF_TEST_HOST_PORT") ?? "2721";
            process = Process.Start(new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("NODE") ?? "node",
                Arguments = "\"" + script + "\" --rails-port " + railsPort + " --host-port " + hostPort + " --exit-with-stdin",
                WorkingDirectory = dir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            var errors = new System.Text.StringBuilder();
            process.ErrorDataReceived += (sender, e) => { if (e.Data != null) lock (errors) errors.AppendLine(e.Data); };
            process.BeginErrorReadLine();
            var readLine = process.StandardOutput.ReadLineAsync();
            var line = readLine.Wait(30000) ? readLine.Result : null;
            var ready = line == null ? null : GameFuseMultiplayerJson.Parse(line) as IDictionary<string, object>;
            if (ready == null || !(ready["ready"] is bool) || !(bool)ready["ready"])
            {
                Stop();
                lock (errors) throw new InvalidOperationException("The test stack did not start. Output: " + line + "\n" + errors);
            }
            ApiUrl = (string)ready["apiUrl"];
            ServersGameId = Convert.ToString(ready["gameId"]);
            ServersGameToken = (string)ready["gameToken"];
            // The P2P Multiplayer game: "relayGameId" in the stack's answer, or "p2pGameId" when it has no such key.
            string key = ready.ContainsKey("relayGameId") ? "relay" : "p2p";
            GameId = Convert.ToString(ready[key + "GameId"]);
            GameToken = (string)ready[key + "GameToken"];
            // Keep reading stdout so the stack never blocks on a full pipe.
            Task.Run(async () => { try { while (await process.StandardOutput.ReadLineAsync() != null) { } } catch (Exception) { } });
        }

        [OneTimeTearDown]
        public void Stop()
        {
            if (process == null) return;
            try { process.StandardInput.Close(); } catch (Exception) { } // --exit-with-stdin: it stops itself
            try { if (!process.WaitForExit(5000)) process.Kill(); } catch (Exception) { }
            process.Dispose();
            process = null;
        }
    }

    /// <summary>What a session's events gave, in order.</summary>
    public class SessionRecorder
    {
        public readonly GameFuseP2PSession Session;
        public readonly List<string> Messages = new List<string>();   // "type|data as JSON|from id"
        public readonly List<string> States = new List<string>();     // "state as JSON|patch as JSON"
        public readonly List<string> Hosts = new List<string>();      // "host id|isMe"
        public readonly List<bool> IsHostAtHostEvent = new List<bool>();
        public readonly List<int> PlayerCounts = new List<int>();
        public readonly List<GameFuseP2PRound> Rounds = new List<GameFuseP2PRound>();
        public int Reconnecting, Reconnected;
        public string ClosedReason, ClosedDetail;
        public readonly List<int> Threads = new List<int>();

        public SessionRecorder(GameFuseP2PSession session)
        {
            Session = session;
            session.OnMessage((type, data, from) => { Messages.Add(type + "|" + GameFuseMultiplayerJson.Serialize(data) + "|" + from.Id); Threads.Add(System.Threading.Thread.CurrentThread.ManagedThreadId); });
            session.OnState((state, patch) => States.Add(P2PTests.Sorted(state) + "|" + P2PTests.Sorted(patch)));
            session.OnHost((host, isMe) => { Hosts.Add(host.Id + "|" + isMe); IsHostAtHostEvent.Add(session.IsHost); });
            session.OnPlayers(players => PlayerCounts.Add(players.Count));
            session.OnRound(round => Rounds.Add(round));
            session.OnReconnecting(() => Reconnecting++);
            session.OnReconnected(() => Reconnected++);
            session.OnClosed((reason, detail) => { ClosedReason = reason; ClosedDetail = detail; });
        }
    }

    /// <summary>Answers the calls to GameFuse from memory: a guest player, and the P2P Multiplayer
    /// settings given as JSON text. No network.</summary>
    public class FakeGameFuse : IGameFuseP2PHttp
    {
        private readonly string configJson;
        public readonly List<string> Calls = new List<string>(); // "GET /api/v3/p2p/config"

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

    public static class P2PTestRun
    {
        /// <summary>Runs an async test body inside a [UnityTest].</summary>
        public static IEnumerator Async(Func<Task> body, float seconds = 90)
        {
            var task = body();
            float limit = Time.realtimeSinceStartup + seconds;
            while (!task.IsCompleted)
            {
                if (Time.realtimeSinceStartup > limit) Assert.Fail("The test did not finish in " + seconds + " seconds.");
                yield return null;
            }
            if (task.IsFaulted) ExceptionDispatchInfo.Capture(task.Exception.InnerException).Throw();
        }

        public static Task Wait(int milliseconds)
        {
            return GameFuseP2PUnityTime.Delay(milliseconds);
        }

        public static async Task Until(Func<bool> condition, string what, float seconds = 20)
        {
            float limit = Time.realtimeSinceStartup + seconds;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > limit) Assert.Fail("Waited " + seconds + " seconds for: " + what);
                await Wait(20);
            }
        }

        public static async Task<T> Throws<T>(Func<Task> call) where T : Exception
        {
            try { await call(); }
            catch (T expected) { return expected; }
            Assert.Fail("Expected " + typeof(T).Name + ", but nothing was thrown.");
            return null;
        }
    }
}
