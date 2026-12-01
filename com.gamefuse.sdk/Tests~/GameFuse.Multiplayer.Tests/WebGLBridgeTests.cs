using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace GameFuseCSharp.Tests
{
    /// <summary>The bridge a Unity WebGL build uses: Runtime/Multiplayer/Unity/GameFuseMultiplayerWebGL.jslib
    /// runs in Node (webgl-bridge-harness.mjs) with GameFuse's browser client, as it would in the page,
    /// and talks to the C# client over stdin/stdout instead of DllImport and SendMessage.</summary>
    public sealed class NodeWebGLBridge : IGameFuseMultiplayerBridge, IDisposable
    {
        private readonly Process node;
        private readonly object writeLock = new object();

        public NodeWebGLBridge()
        {
            var harness = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../webgl-bridge-harness.mjs"));
            var start = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("NODE") ?? "node",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(harness);
            node = Process.Start(start);
            node.ErrorDataReceived += (s, e) => { if (e.Data != null) Console.Error.WriteLine("bridge: " + e.Data); };
            node.BeginErrorReadLine();
            // Each line is what SendMessage would hand to GameFuseMultiplayerDispatcher.OnBridgeEvent.
            node.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) GameFuseMultiplayerBridgeEvents.Receive(e.Data); };
            node.BeginOutputReadLine();
        }

        private void Run(string fn, params object[] args)
        {
            var line = GameFuseMultiplayerJson.Serialize(new Dictionary<string, object> { { "fn", fn }, { "args", new List<object>(args) } });
            lock (writeLock) { node.StandardInput.WriteLine(line); node.StandardInput.Flush(); }
        }

        public void Create(int clientId, string optionsJson) { Run("GameFuseMP_Create", clientId, optionsJson); }
        public void Call(int clientId, int callId, string method, string argsJson) { Run("GameFuseMP_Call", clientId, callId, method, argsJson); }
        public void RoomSend(int roomId, string type, string dataJson) { Run("GameFuseMP_RoomSend", roomId, type, dataJson); }
        public void RoomLeave(int roomId) { Run("GameFuseMP_RoomLeave", roomId); }

        public void Dispose()
        {
            try { node.StandardInput.Close(); node.WaitForExit(3000); } catch (Exception) { }
            try { if (!node.HasExited) node.Kill(); } catch (Exception) { }
        }
    }

    [Collection("stack")]
    public class WebGLBridgeTests : IDisposable
    {
        private readonly TestStack stack;
        private readonly NodeWebGLBridge bridge = new NodeWebGLBridge();

        public WebGLBridgeTests(TestStack stack)
        {
            this.stack = stack;
        }

        public void Dispose() { bridge.Dispose(); }

        private GameFuseMultiplayer WebGLClient()
        {
            return new GameFuseMultiplayer(new GameFuseMultiplayerOptions
            {
                GameId = stack.GameId, GameToken = stack.GameToken, ApiUrl = stack.ApiUrl,
                DispatchImmediately = true, Bridge = bridge,
            });
        }

        private static string UniqueQueue() { return "w" + Guid.NewGuid().ToString("N").Substring(0, 12); }

        [Fact]
        public async Task AWebGLPlayerAndADesktopPlayerAreMatchedAndTalk()
        {
            var web = WebGLClient();
            var desktop = stack.Client();
            Assert.True(web.UsesBridge);
            await Task.WhenAll(web.SignInAsGuest(), desktop.SignInAsGuest());
            Assert.True(web.IsSignedIn);
            Assert.True(web.IsGuest);

            var queue = UniqueQueue();
            var options = new Dictionary<string, object> { { "clientVersion", "1" } };
            var a = new RoomRecorder(await web.JoinQueue(queue, options));
            var b = new RoomRecorder(await desktop.JoinQueue(queue, options));
            await a.Message("started");
            await b.Message("started");

            Assert.Equal(6, a.Room.Code.Length);
            Assert.Equal(a.Room.Code, b.Room.Code);
            Assert.Equal(0, a.Room.Me.Seat);
            Assert.StartsWith("Guest-", a.Room.Me.Name);
            Assert.Equal(3, a.Room.ReconnectSeconds);
            await a.WaitFor(e => e.Kind == "players" && ((IReadOnlyList<GameFuseRoomPlayer>)e.Data).Count == 2, "2 players");

            // WebGL -> desktop, with nested data
            var data = new Dictionary<string, object> { { "int", 7 }, { "fraction", 4.25 }, { "text", "héllo" }, { "list", new object[] { 1, "two", null } }, { "flag", true } };
            a.Room.Send("move", data);
            var atB = Values.Map((await b.Message("move")).Data);
            Assert.Equal(a.Room.Me.Id, (long)atB["from"]);
            Assert.True(Values.DeepEqual(data, atB["data"]), "desktop got " + GameFuseMultiplayerJson.Serialize(atB["data"]));

            // desktop -> WebGL
            b.Room.Send("ping", 123);
            var ping = Values.Map((await a.Message("ping")).Data);
            Assert.Equal(b.Room.Me.Id, (long)ping["from"]);
            Assert.Equal(123L, ping["data"]);

            // leaving from WebGL: closed "left" here, "quit" for the other player
            a.Room.Leave();
            Assert.Equal("left", (await a.Closed()).Type);
            Assert.True(a.Room.IsClosed);
            Assert.Equal("quit", Values.Map((await b.Message("left")).Data)["how"]);
            a.Room.Send("after", 1); // does nothing once closed
            b.Room.Leave();
        }

        [Fact]
        public async Task CreateRoomOnWebGLAndJoinItByCodeFromDesktop()
        {
            var web = WebGLClient();
            var desktop = stack.Client();
            await Task.WhenAll(web.SignInAsGuest(), desktop.SignInAsGuest());
            var created = await web.CreateRoom(new Dictionary<string, object> { { "skin", "red" } });
            Assert.Equal(6, created.Code.Length);
            var joined = await desktop.JoinRoom(created.Code);
            Assert.Equal(created.Code, joined.Code);
            var a = new RoomRecorder(created);
            await a.Message("joined", where: d => (long)Values.Map(d)["id"] == joined.Me.Id);
            created.Leave();
            joined.Leave();
        }

        [Fact]
        public async Task ErrorsComeBackAsGameFuseMultiplayerExceptions()
        {
            var web = WebGLClient();
            await web.SignInAsGuest();
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => web.JoinRoom("ZZZZZZ"));
            Assert.Equal(404, error.Status);
            Assert.Contains("no open room", error.Message);

            var stranger = WebGLClient();   // not signed in
            var notSignedIn = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => stranger.JoinQueue(UniqueQueue()));
            Assert.Contains("Sign in", notSignedIn.Message);
        }

        [Fact]
        public async Task ResumeWithNothingToResumeIsNull()
        {
            var web = WebGLClient();
            await web.SignInAsGuest();
            Assert.Null(await web.Resume());
        }
    }
}
