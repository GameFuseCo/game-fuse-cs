using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>Starts the shared GameFuse multiplayer test stack (a fake GameFuse API and the real
    /// multiplayer host) from game-fuse-rails/multiplayer/scripts/test-stack.mjs, once for all the
    /// tests in the "stack" collection, and stops it afterwards.
    ///
    /// The multiplayer folder is GAMEFUSE_MULTIPLAYER_DIR, else ../game-fuse-rails/multiplayer next
    /// to this repository. Ports: GF_TEST_RAILS_PORT (3192) and GF_TEST_HOST_PORT (2692).</summary>
    public sealed class TestStack : IAsyncLifetime
    {
        public string ApiUrl { get; private set; }
        public string HostUrl { get; private set; }
        public string GameId { get; private set; }
        public string GameToken { get; private set; }
        /// <summary>The stack's game that is set to P2P Multiplayer.</summary>
        public string P2PGameId { get; private set; }
        public string P2PGameToken { get; private set; }

        private Process process;

        public async Task InitializeAsync()
        {
            var dir = MultiplayerDir();
            var script = Path.Combine(dir, "scripts", "test-stack.mjs");
            if (!File.Exists(script))
            {
                throw new InvalidOperationException("Cannot find " + script + ". Set GAMEFUSE_MULTIPLAYER_DIR to the game-fuse-rails/multiplayer folder.");
            }
            var railsPort = Environment.GetEnvironmentVariable("GF_TEST_RAILS_PORT") ?? "3192";
            var hostPort = Environment.GetEnvironmentVariable("GF_TEST_HOST_PORT") ?? "2692";
            var start = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("NODE") ?? "node",
                WorkingDirectory = dir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in new[] { script, "--rails-port", railsPort, "--host-port", hostPort, "--exit-with-stdin" }) start.ArgumentList.Add(arg);
            process = Process.Start(start);
            var errors = new System.Text.StringBuilder();
            process.ErrorDataReceived += (sender, e) => { if (e.Data != null) lock (errors) errors.AppendLine(e.Data); };
            process.BeginErrorReadLine();

            var readLine = process.StandardOutput.ReadLineAsync();
            var finished = await Task.WhenAny(readLine, Task.Delay(30000));
            var line = finished == readLine ? readLine.Result : null;
            var ready = line == null ? null : GameFuseMultiplayerJson.Parse(line) as IDictionary<string, object>;
            if (ready == null || !(ready["ready"] is bool) || !(bool)ready["ready"])
            {
                await DisposeAsync();
                lock (errors) throw new InvalidOperationException("The test stack did not start. Output: " + line + "\n" + errors);
            }
            ApiUrl = (string)ready["apiUrl"];
            HostUrl = (string)ready["hostUrl"];
            GameId = Convert.ToString(ready["gameId"]);
            GameToken = (string)ready["gameToken"];
            // "relayGameId" in the stack's answer, or "p2pGameId" when it has no such key.
            string key = ready.ContainsKey("relayGameId") ? "relay" : "p2p";
            P2PGameId = Convert.ToString(ready[key + "GameId"]);
            P2PGameToken = (string)ready[key + "GameToken"];
            // Keep reading stdout so the stack never blocks on a full pipe.
            _ = Task.Run(async () => { try { while (await process.StandardOutput.ReadLineAsync() != null) { } } catch (Exception) { } });
        }

        public Task DisposeAsync()
        {
            if (process == null) return Task.CompletedTask;
            try { process.StandardInput.Close(); } catch (Exception) { } // --exit-with-stdin: it stops itself
            try
            {
                if (!process.WaitForExit(5000)) process.Kill(true);
            }
            catch (Exception) { }
            process.Dispose();
            process = null;
            return Task.CompletedTask;
        }

        public GameFuseMultiplayer Client(IGameFuseMultiplayerStorage storage = null, bool immediate = true, bool autoReconnect = true)
        {
            return new GameFuseMultiplayer(new GameFuseMultiplayerOptions
            {
                GameId = GameId,
                GameToken = GameToken,
                ApiUrl = ApiUrl,
                Storage = storage ?? new GameFuseMemoryStorage(),
                DispatchImmediately = immediate,
                AutoReconnect = autoReconnect,
            });
        }

        private static string MultiplayerDir()
        {
            var fromEnv = Environment.GetEnvironmentVariable("GAMEFUSE_MULTIPLAYER_DIR");
            if (!string.IsNullOrEmpty(fromEnv)) return Path.GetFullPath(fromEnv);
            // The repository root is the folder that holds com.gamefuse.sdk.
            var at = new DirectoryInfo(AppContext.BaseDirectory);
            while (at != null && !Directory.Exists(Path.Combine(at.FullName, "com.gamefuse.sdk"))) at = at.Parent;
            if (at == null) throw new InvalidOperationException("Cannot find the repository root; set GAMEFUSE_MULTIPLAYER_DIR.");
            return Path.GetFullPath(Path.Combine(at.FullName, "..", "game-fuse-rails", "multiplayer"));
        }
    }

    [CollectionDefinition("stack")]
    public class StackCollection : ICollectionFixture<TestStack>
    {
    }
}
