using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace GameFuseCSharp.Tests
{
    /// <summary>The client against the real multiplayer host (and a fake GameFuse API), using the
    /// SDK test room from test-stack.mjs: 2 players, echo/broadcast, 'end', 'kickme', 'whoami',
    /// joined/dropped/returned/left broadcasts, seats held 3 seconds.</summary>
    [Collection("stack")]
    public class MultiplayerTests
    {
        private readonly TestStack stack;

        public MultiplayerTests(TestStack stack)
        {
            this.stack = stack;
        }

        private static string UniqueQueue()
        {
            return "q" + Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        // Two signed-in guests matched through one queue.
        private async Task<(GameFuseMultiplayer mpA, RoomRecorder a, GameFuseMultiplayer mpB, RoomRecorder b)> MatchTwo(bool autoReconnect = true)
        {
            var mpA = stack.Client(autoReconnect: autoReconnect);
            var mpB = stack.Client(autoReconnect: autoReconnect);
            await Task.WhenAll(mpA.SignInAsGuest(), mpB.SignInAsGuest());
            var queue = UniqueQueue();
            var roomA = await mpA.JoinQueue(queue, new Dictionary<string, object> { { "clientVersion", "1" } });
            var roomB = await mpB.JoinQueue(queue, new Dictionary<string, object> { { "clientVersion", "1" } });
            var a = new RoomRecorder(roomA);
            var b = new RoomRecorder(roomB);
            await a.Message("started");
            await b.Message("started");
            return (mpA, a, mpB, b);
        }

        [Fact]
        public async Task GuestSignInMakesAGuestAndReusesTheSavedOne()
        {
            var storage = new GameFuseMemoryStorage();
            var first = stack.Client(storage);
            Assert.False(first.IsSignedIn);
            await first.SignInAsGuest();
            Assert.True(first.IsSignedIn);
            Assert.True(first.IsGuest);
            Assert.False(string.IsNullOrEmpty(first.Token));
            Assert.Equal(first.Token, storage.GetItem("gamefuse.guest." + stack.GameId));

            // A later run with the same storage is the same guest, without asking GameFuse again.
            var second = stack.Client(storage);
            await second.SignInAsGuest();
            Assert.Equal(first.Token, second.Token);

            // A different device (storage) is a different guest.
            var other = stack.Client();
            await other.SignInAsGuest();
            Assert.NotEqual(first.Token, other.Token);
        }

        [Fact]
        public async Task JoiningWithoutSigningInSaysToSignIn()
        {
            var mp = stack.Client();
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.JoinQueue(UniqueQueue()));
            Assert.Contains("Sign in before joining", error.Message);
            Assert.Null(error.Code);
            await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.CreateRoom());
            await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.JoinRoom("ABCDEF"));
        }

        [Fact]
        public async Task BadGuestCredentialsAreAnError()
        {
            var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions { GameId = stack.GameId, GameToken = "wrong", ApiUrl = stack.ApiUrl });
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.SignInAsGuest());
            Assert.Equal(401, error.Status);
            Assert.False(mp.IsSignedIn);
        }

        [Fact]
        public async Task AnUnreachableApiIsAnError()
        {
            var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions { GameId = stack.GameId, GameToken = stack.GameToken, ApiUrl = "http://127.0.0.1:1" });
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.SignInAsGuest());
            Assert.Contains("Could not reach", error.Message);
        }

        [Fact]
        public async Task QueueMatchesTwoPlayersWithHelloMeSeatCodeAndPlayers()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            var roomA = a.Room;
            var roomB = b.Room;

            Assert.NotNull(roomA.Code);
            Assert.Equal(6, roomA.Code.Length);
            Assert.Equal(roomA.Code, roomB.Code);
            Assert.Equal(0, roomA.Me.Seat);
            Assert.Equal(1, roomB.Me.Seat);
            Assert.NotEqual(roomA.Me.Id, roomB.Me.Id);
            Assert.StartsWith("Guest-", roomA.Me.Name);
            Assert.Equal(3, roomA.ReconnectSeconds);

            // 'players' arrived before the listener was added: it is replayed with the latest list.
            var players = (IReadOnlyList<GameFuseRoomPlayer>)(await b.WaitFor(e => e.Kind == "players" && ((IReadOnlyList<GameFuseRoomPlayer>)e.Data).Count == 2, "2 players")).Data;
            Assert.Equal(new[] { 0, 1 }, players.Select(p => p.Seat).OrderBy(s => s).ToArray());
            Assert.Contains(players, p => p.Id == roomA.Me.Id && p.Connected);
            Assert.Contains(players, p => p.Id == roomB.Me.Id && p.Connected && p.Name == roomB.Me.Name);
            await a.WaitFor(e => e.Kind == "players" && ((IReadOnlyList<GameFuseRoomPlayer>)e.Data).Count == 2, "2 players");

            // Messages sent before anyone listened ('joined', 'started') were kept, not lost.
            var started = Values.Map((await a.Message("started")).Data);
            Assert.Equal(roomA.Code, started["roomCode"]);
            Assert.Equal(2, ((IList<object>)started["players"]).Count);
            await a.Message("joined", where: d => (long)Values.Map(d)["id"] == roomA.Me.Id);

            roomA.Leave();
            roomB.Leave();
        }

        [Fact]
        public async Task MessagesRoundTripBothWays()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            var data = new Dictionary<string, object>
            {
                { "text", "héllo \"world\" ✓" },
                { "int", 42 },
                { "negative", -7 },
                { "big", 5000000000L },
                { "fraction", 1.5 },
                { "yes", true },
                { "no", false },
                { "nothing", null },
                { "list", new object[] { 1, "two", new List<object> { 3, 4.25 }, null } },
                { "nested", new Dictionary<string, object> { { "a", new Dictionary<string, object> { { "b", new[] { true, false } } } } } },
                { "long", new string('x', 300) },
                { "empty", new Dictionary<string, object>() },
            };

            a.Room.Send("move", data);
            var atB = Values.Map((await b.Message("move")).Data);
            var atA = Values.Map((await a.Message("move")).Data);
            Assert.Equal(a.Room.Me.Id, (long)atB["from"]);
            Assert.True(Values.DeepEqual(data, atB["data"]), "B got " + GameFuseMultiplayerJson.Serialize(atB["data"]));
            Assert.True(Values.DeepEqual(data, atA["data"]));
            Assert.IsType<long>(Values.Map(atB["data"])["int"]);
            Assert.IsType<double>(Values.Map(atB["data"])["fraction"]);

            // The other way, with a plain value and with no data at all.
            b.Room.Send("ping", 123);
            var ping = Values.Map((await a.Message("ping")).Data);
            Assert.Equal(b.Room.Me.Id, (long)ping["from"]);
            Assert.Equal(123L, ping["data"]);

            b.Room.Send("bare");
            var bare = Values.Map((await a.Message("bare")).Data);
            Assert.Null(bare["data"]);

            // whoami comes back only to the sender, with the join options.
            a.Room.Send("whoami");
            var you = Values.Map((await a.Message("you")).Data);
            Assert.Equal(a.Room.Me.Id, (long)you["id"]);
            Assert.Equal(0L, you["seat"]);
            Assert.Equal("1", Values.Map(you["options"])["clientVersion"]);
            await Task.Delay(300);
            Assert.DoesNotContain(b.All(), e => e.Type == "you");

            Assert.Throws<ArgumentException>(() => a.Room.Send(""));
            a.Room.Leave();
            b.Room.Leave();
        }

        [Fact]
        public async Task CreateRoomThenJoinRoomByCode()
        {
            var host = stack.Client();
            var guest = stack.Client();
            await host.SignInAsGuest();
            await guest.SignInAsGuest();

            var created = await host.CreateRoom(new Dictionary<string, object> { { "skin", "red" } });
            Assert.Equal(6, created.Code.Length);
            Assert.Equal(0, created.Me.Seat);
            var a = new RoomRecorder(created);

            var joined = await guest.JoinRoom(created.Code, new Dictionary<string, object> { { "skin", "blue" } });
            var b = new RoomRecorder(joined);
            Assert.Equal(created.Code, joined.Code);
            Assert.Equal(1, joined.Me.Seat);

            var joinedMessage = Values.Map((await a.Message("joined", where: d => (long)Values.Map(d)["id"] == joined.Me.Id)).Data);
            Assert.Equal("blue", Values.Map(joinedMessage["options"])["skin"]);
            await a.Message("started");
            await b.Message("started");

            // createRoom with a game mode (no room code of its own: falls back to "default").
            var other = await guest.CreateRoom("somemode");
            Assert.Equal(6, other.Code.Length);
            other.Leave();
            created.Leave();
            joined.Leave();
        }

        [Fact]
        public async Task JoinRoomWithABadCodeIsAnError()
        {
            var mp = stack.Client();
            await mp.SignInAsGuest();
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.JoinRoom("ZZZZZZ"));
            Assert.Equal(404, error.Status);
            Assert.Contains("no open room", error.Message);
            Assert.Null(error.Code);
        }

        [Fact]
        public async Task LeaveClosesWithLeftAndTheOtherPlayerHearsQuit()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            var leaverId = a.Room.Me.Id;
            a.Room.Leave();
            var closed = await a.Closed();
            Assert.Equal("left", closed.Type);
            Assert.True(a.Room.IsClosed);

            var left = Values.Map((await b.Message("left")).Data);
            Assert.Equal(leaverId, (long)left["id"]);
            Assert.Equal("quit", left["how"]);
            await b.WaitFor(e => e.Kind == "players" && ((IReadOnlyList<GameFuseRoomPlayer>)e.Data).Count == 1, "1 player left");
            Assert.DoesNotContain(b.All(), e => e.Kind == "closed");

            // Sending or leaving again after closing does nothing.
            a.Room.Send("move", 1);
            a.Room.Leave();
            b.Room.Leave();
            Assert.Equal("left", (await b.Closed()).Type);
        }

        [Fact]
        public async Task EndClosesTheRoomForEveryoneWithEnded()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            a.Room.Send("end", new Dictionary<string, object> { { "winner", a.Room.Me.Id } });
            Assert.Equal("ended", (await a.Closed()).Type);
            Assert.Equal("ended", (await b.Closed()).Type);
        }

        [Fact]
        public async Task KickmeClosesThatPlayerWithKicked()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            var kickedId = a.Room.Me.Id;
            a.Room.Send("kickme");
            var closed = await a.Closed();
            Assert.Equal("kicked", closed.Type);
            Assert.Equal("asked to", closed.Data);
            var left = Values.Map((await b.Message("left")).Data);
            Assert.Equal(kickedId, (long)left["id"]);
            Assert.DoesNotContain(b.All(), e => e.Kind == "closed");
            b.Room.Leave();
        }

        [Fact]
        public async Task ADroppedConnectionReconnectsAndMessagesFlowAgain()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            var code = a.Room.Code;
            var me = a.Room.Me;

            a.Room.DropConnection();
            await a.Kind("reconnecting");
            Assert.True(a.Room.IsReconnecting || a.All().Any(e => e.Kind == "reconnected"));
            a.Room.Send("lost-in-the-gap", 1); // not sent while the connection is down

            await b.Message("dropped", where: d => (long)Values.Map(d)["id"] == me.Id);
            await a.Kind("reconnected", 15000);
            Assert.False(a.Room.IsReconnecting);
            Assert.False(a.Room.IsClosed);
            Assert.Equal(code, a.Room.Code);
            Assert.Equal(me.Id, a.Room.Me.Id);
            Assert.Equal(me.Seat, a.Room.Me.Seat);
            await b.Message("returned", where: d => (long)Values.Map(d)["id"] == me.Id);

            a.Room.Send("after", "a to b");
            Assert.Equal("a to b", Values.Map((await b.Message("after")).Data)["data"]);
            b.Room.Send("after2", "b to a");
            Assert.Equal("b to a", Values.Map((await a.Message("after2")).Data)["data"]);
            Assert.DoesNotContain(b.All(), e => e.Type == "lost-in-the-gap");
            Assert.DoesNotContain(a.All(), e => e.Kind == "closed");

            a.Room.Leave();
            b.Room.Leave();
        }

        [Fact]
        public async Task WithoutAutoReconnectADropClosesWithLost()
        {
            var (mpA, a, mpB, b) = await MatchTwo(autoReconnect: false);
            a.Room.DropConnection();
            Assert.Equal("lost", (await a.Closed()).Type);
            Assert.DoesNotContain(a.All(), e => e.Kind == "reconnecting");
            b.Room.Leave();
        }

        [Fact]
        public async Task ResumeGetsBackIntoTheRoomWhileTheSeatIsHeld()
        {
            var storageA = new GameFuseMemoryStorage();
            var mpA = stack.Client(storageA, autoReconnect: false);
            var mpB = stack.Client();
            await mpA.SignInAsGuest();
            await mpB.SignInAsGuest();
            var created = await mpA.CreateRoom();
            var a = new RoomRecorder(created);
            var b = new RoomRecorder(await mpB.JoinRoom(created.Code));
            await b.Message("started");

            // What a game that crashed now would have saved.
            var sessionKey = "gamefuse.room." + stack.GameId;
            var saved = storageA.GetItem(sessionKey);
            Assert.NotNull(saved);
            Assert.Null(await stack.Client().Resume()); // nothing saved: nothing to resume

            created.DropConnection();
            Assert.Equal("lost", (await a.Closed()).Type);
            Assert.Null(storageA.GetItem(sessionKey)); // cleared on close

            var restarted = new GameFuseMemoryStorage();
            restarted.SetItem(sessionKey, saved);
            var mpAgain = stack.Client(restarted);
            var resumed = await mpAgain.Resume();
            Assert.NotNull(resumed);
            Assert.Equal(created.Code, resumed.Code);
            Assert.Equal(created.Me.Id, resumed.Me.Id);
            var again = new RoomRecorder(resumed);
            await b.Message("returned", where: d => (long)Values.Map(d)["id"] == created.Me.Id);
            resumed.Send("hi", "back");
            Assert.Equal("back", Values.Map((await b.Message("hi")).Data)["data"]);
            resumed.Leave();
            Assert.Equal("left", (await again.Closed()).Type);
            b.Room.Leave();
        }

        [Fact]
        public async Task AStaleSavedGuestIsReplacedOnce()
        {
            var storage = new GameFuseMemoryStorage();
            storage.SetItem("gamefuse.guest." + stack.GameId, "a-guest-that-no-longer-exists");
            var mp = stack.Client(storage);
            await mp.SignInAsGuest();
            Assert.Equal("a-guest-that-no-longer-exists", mp.Token);

            var room = await mp.CreateRoom(); // the ticket is refused (401), a new guest is made, the join goes on
            Assert.NotEqual("a-guest-that-no-longer-exists", mp.Token);
            Assert.Equal(mp.Token, storage.GetItem("gamefuse.guest." + stack.GameId));
            Assert.Equal(6, room.Code.Length);
            room.Leave();
        }

        [Fact]
        public async Task ASignedInPlayersBadTokenIsNotRetriedAsAGuest()
        {
            var mp = stack.Client();
            mp.UseToken("not-a-real-token");
            Assert.False(mp.IsGuest);
            var error = await Assert.ThrowsAsync<GameFuseMultiplayerException>(() => mp.CreateRoom());
            Assert.Equal(401, error.Status);
            Assert.Equal("not-a-real-token", mp.Token);
        }

        [Fact]
        public async Task QueuedEventsWaitForDispatchEvents()
        {
            var storage = new GameFuseMemoryStorage();
            var mpA = stack.Client(storage, immediate: false);
            var mpB = stack.Client();
            await mpA.SignInAsGuest();
            // Storage writes wait for the pump too (so PlayerPrefs is only touched on Unity's main thread).
            Assert.Null(storage.GetItem("gamefuse.guest." + stack.GameId));
            mpA.DispatchEvents();
            Assert.Equal(mpA.Token, storage.GetItem("gamefuse.guest." + stack.GameId));

            await mpB.SignInAsGuest();
            var roomA = await mpA.CreateRoom();
            var a = new RoomRecorder(roomA);
            var roomB = await mpB.JoinRoom(roomA.Code);
            var b = new RoomRecorder(roomB);
            await b.Message("started");
            roomB.Send("hello-a", 1);
            await Task.Delay(500);
            Assert.DoesNotContain(a.All(), e => e.Kind == "message");

            var thread = Environment.CurrentManagedThreadId;
            var threads = new List<int>();
            roomA.OnMessage((type, data) => threads.Add(Environment.CurrentManagedThreadId));
            Assert.True(mpA.DispatchEvents() > 0);
            await a.Message("hello-a", 1000);
            await a.Message("started", 1000);
            Assert.All(threads, t => Assert.Equal(thread, t));
            Assert.NotNull(roomA.Players);

            roomA.Leave();
            roomB.Leave();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!a.All().Any(e => e.Kind == "closed") && DateTime.UtcNow < until)
            {
                mpA.DispatchEvents();
                await Task.Delay(20);
            }
            Assert.Equal("left", (await a.Closed(100)).Type);
        }

        [Fact]
        public async Task ListenerExceptionsAreReportedNotFatal()
        {
            var errors = new List<Exception>();
            var mpA = new GameFuseMultiplayer(new GameFuseMultiplayerOptions
            {
                GameId = stack.GameId, GameToken = stack.GameToken, ApiUrl = stack.ApiUrl,
                DispatchImmediately = true, OnListenerError = e => { lock (errors) errors.Add(e); },
            });
            var mpB = stack.Client();
            await mpA.SignInAsGuest();
            await mpB.SignInAsGuest();
            var roomA = await mpA.CreateRoom();
            roomA.OnMessage((type, data) => throw new InvalidOperationException("boom"));
            var a = new RoomRecorder(roomA);
            var roomB = await mpB.JoinRoom(roomA.Code);
            await a.Message("started");
            roomB.Send("still-works", 1);
            await a.Message("still-works");
            lock (errors) Assert.Contains(errors, e => e.Message == "boom");
            roomA.Leave();
            roomB.Leave();
        }

        [Fact]
        public async Task RemovingAListenerStopsIt()
        {
            var (mpA, a, mpB, b) = await MatchTwo();
            int heard = 0;
            var remove = a.Room.OnMessage((type, data) => { if (type == "count") heard++; });
            b.Room.Send("count", 1);
            await a.Message("count");
            remove();
            b.Room.Send("count", 2);
            await a.WaitFor(e => e.Kind == "message" && e.Type == "count", "second count", skip: 1);
            Assert.Equal(1, heard);
            a.Room.Leave();
            b.Room.Leave();
        }
    }
}
