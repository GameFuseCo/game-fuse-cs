using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>The plain C# part of GameFuseErrors.CatchErrors / SendError (Runtime/Errors): the queue,
    /// flood limits, batching, answers and the saved file. The Unity hooks are not run here.</summary>
    public class ErrorsTests
    {
        #region fakes
        private class FakeClock
        {
            public DateTime Now = new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);
            public void Advance(double seconds) { Now = Now.AddSeconds(seconds); }
        }

        private class MemoryStore : IGameFuseErrorStore
        {
            public string Json;
            public int Writes;
            public string Read() { return Json; }
            public void Write(string json) { Json = json; Writes++; }

            public List<Dictionary<string, object>> Events
            {
                get
                {
                    if (Json == null) return new List<Dictionary<string, object>>();
                    return ((List<object>)GameFuseMultiplayerJson.Parse(Json)).Cast<Dictionary<string, object>>().ToList();
                }
            }
        }

        private class FakeSender : IGameFuseErrorSender
        {
            public readonly List<(string Url, string Body, Action<long> Done)> Calls = new List<(string, string, Action<long>)>();
            public bool Throw;

            public void Send(string url, string body, Action<long> done)
            {
                if (Throw) throw new InvalidOperationException("no network");
                Calls.Add((url, body, done));
            }

            public Dictionary<string, object> Body(int i) { return (Dictionary<string, object>)GameFuseMultiplayerJson.Parse(Calls[i].Body); }

            public List<Dictionary<string, object>> Events(int i)
            {
                return ((List<object>)Body(i)["events"]).Cast<Dictionary<string, object>>().ToList();
            }

            public void Answer(int i, long status) { Calls[i].Done(status); }
        }

        private const string Url = "https://gamefuse.test/api/v3/errors";

        private static (GameFuseErrorReporter, FakeSender, MemoryStore, FakeClock) Make(bool withGame = true, MemoryStore store = null)
        {
            var clock = new FakeClock();
            var sender = new FakeSender();
            store = store ?? new MemoryStore();
            var reporter = new GameFuseErrorReporter(sender, () => clock.Now) { Url = Url };
            if (withGame) reporter.SetGame("12", "tok");
            reporter.Start(store);
            return (reporter, sender, store, clock);
        }

        private static GameFuseErrorEvent Error(string message, string type = "TestError")
        {
            return new GameFuseErrorEvent { Level = "error", Type = type, Message = message, Handled = true };
        }
        #endregion

        #region save first, then send in batches
        [Fact]
        public void SavesBeforeSendingAndBatchesAboutTwoSecondsLater()
        {
            var (reporter, sender, store, clock) = Make();
            Assert.True(reporter.Capture(Error("one")));
            reporter.Pump();
            Assert.Single(store.Events);
            Assert.Empty(sender.Calls);

            clock.Advance(1);
            reporter.Capture(Error("two"));
            reporter.Capture(Error("three"));
            clock.Advance(0.9);
            reporter.Pump();
            Assert.Empty(sender.Calls);
            Assert.Equal(3, store.Events.Count);

            clock.Advance(0.2);
            reporter.Pump();
            Assert.Single(sender.Calls);
            Assert.Equal(Url, sender.Calls[0].Url);
            Assert.Equal(new[] { "one", "two", "three" }, sender.Events(0).Select(e => (string)e["message"]));
            Assert.True(reporter.Sending);

            reporter.Pump(); // one request at a time
            Assert.Single(sender.Calls);
        }

        [Fact]
        public void BodyFollowsTheContract()
        {
            var (reporter, sender, _, clock) = Make();
            reporter.Environment = new GameFuseErrorEnvironment
            {
                Platform = "unity", Sdk = GameFuseErrorReporter.SdkName, Release = "1.0.3",
                Os = "Windows 11", Device = "PC", UserId = 4512, Scene = "Level2",
            };
            var context = new Dictionary<string, object> { { "level_number", 3 } };
            reporter.Capture(GameFuseErrorEvent.FromMessage("Boss fight broke", "error", true, context));
            clock.Advance(2);
            reporter.Pump();

            var body = sender.Body(0);
            Assert.Equal(12L, body["game_id"]);
            Assert.Equal("tok", body["game_token"]);
            var e = sender.Events(0).Single();
            Assert.Equal("error", e["level"]);
            Assert.Equal("Boss fight broke", e["message"]);
            Assert.Equal(true, e["handled"]);
            Assert.Equal(false, e["from_last_session"]);
            Assert.Equal("unity", e["platform"]);
            Assert.Equal("game-fuse-cs " + GameFuseErrorReporter.SdkVersion, e["sdk"]);
            Assert.Equal("1.0.3", e["release"]);
            Assert.Equal("Windows 11", e["os"]);
            Assert.Equal("PC", e["device"]);
            Assert.Equal(4512L, e["user_id"]);
            Assert.Equal("2026-12-01T18:00:00.000Z", e["occurred_at"]);
            Assert.False(e.ContainsKey("fingerprint"));
            Assert.True(e.ContainsKey("stack"));
            var sentContext = (Dictionary<string, object>)e["context"];
            Assert.Equal("Level2", sentContext["scene"]);
            Assert.Equal(3L, sentContext["level_number"]);
            Assert.False(context.ContainsKey("scene")); // the game's own dictionary is not changed
        }

        [Fact]
        public void NothingIsSentUntilTheGameIdAndTokenAreKnown()
        {
            var (reporter, sender, store, clock) = Make(withGame: false);
            reporter.Capture(Error("early"));
            clock.Advance(10);
            reporter.Pump();
            Assert.Empty(sender.Calls);
            Assert.Single(store.Events);

            reporter.SetGame("12", "tok");
            reporter.Pump();
            Assert.Single(sender.Calls);
        }

        [Fact]
        public void NothingIsSavedOrSentBeforeStart()
        {
            var clock = new FakeClock();
            var sender = new FakeSender();
            var reporter = new GameFuseErrorReporter(sender, () => clock.Now) { Url = Url };
            reporter.SetGame("12", "tok");
            reporter.Capture(Error("before start"));
            clock.Advance(5);
            reporter.Pump();
            Assert.Empty(sender.Calls);
            Assert.Equal(1, reporter.QueuedCount);
        }

        [Fact]
        public void ACrashIsSentAtOnce()
        {
            var (reporter, sender, _, _) = Make();
            reporter.Capture(GameFuseErrorEvent.Crash("dying", false));
            reporter.Pump();
            Assert.Single(sender.Calls);
            Assert.Equal("crash", sender.Events(0)[0]["level"]);
        }

        [Fact]
        public void AtMost25EventsARequestAndTheRestRightAfter()
        {
            var (reporter, sender, store, clock) = Make();
            reporter.MaxPerMinute = 1000;
            for (int i = 0; i < 40; i++) reporter.Capture(Error("e" + i));
            clock.Advance(2);
            reporter.Pump();
            Assert.Equal(25, sender.Events(0).Count);
            sender.Answer(0, 202);
            Assert.Equal(15, store.Events.Count);
            Assert.Equal("e25", store.Events[0]["message"]);

            reporter.Pump();
            Assert.Equal(2, sender.Calls.Count);
            Assert.Equal(15, sender.Events(1).Count);
            sender.Answer(1, 202);
            Assert.Empty(store.Events);
            Assert.Equal("[]", store.Json);
        }

        [Fact]
        public void TheQueueKeepsTheNewest50()
        {
            var (reporter, _, store, _) = Make(withGame: false);
            reporter.MaxPerMinute = 1000;
            for (int i = 0; i < 60; i++) reporter.Capture(Error("e" + i));
            reporter.Pump();
            Assert.Equal(50, store.Events.Count);
            Assert.Equal("e10", store.Events[0]["message"]);
            Assert.Equal("e59", store.Events[49]["message"]);
        }
        #endregion

        #region answers
        [Theory]
        [InlineData(202)]
        [InlineData(400)]
        public void SuccessAndBadRequestRemoveTheEvents(long status)
        {
            var (reporter, sender, store, clock) = Make();
            reporter.Capture(Error("x"));
            clock.Advance(2);
            reporter.Pump();
            sender.Answer(0, status);
            Assert.Empty(store.Events);
            Assert.Equal(0, reporter.QueuedCount);
            Assert.False(reporter.Stopped);

            reporter.Capture(Error("y"));
            clock.Advance(2);
            reporter.Pump();
            Assert.Equal(2, sender.Calls.Count);
        }

        [Fact]
        public void WrongGameTokenRemovesThemAndStopsSendingThisSession()
        {
            var (reporter, sender, store, clock) = Make();
            reporter.Capture(Error("x"));
            clock.Advance(2);
            reporter.Pump();
            sender.Answer(0, 401);
            Assert.Empty(store.Events);
            Assert.True(reporter.Stopped);

            reporter.Capture(Error("y"));
            clock.Advance(5);
            reporter.Pump();
            Assert.Single(sender.Calls);
            Assert.Single(store.Events); // still saved; the next start tries again
        }

        [Theory]
        [InlineData(429)]
        [InlineData(500)]
        [InlineData(503)]
        [InlineData(0)]
        public void BusyServerOrNetworkErrorsKeepThemForTheNextEvent(long status)
        {
            var (reporter, sender, store, clock) = Make();
            reporter.Capture(Error("first"));
            clock.Advance(2);
            reporter.Pump();
            sender.Answer(0, status);
            Assert.Single(store.Events);

            clock.Advance(60);
            reporter.Pump();
            Assert.Single(sender.Calls); // no retry loop on its own

            reporter.Capture(Error("second"));
            clock.Advance(2);
            reporter.Pump();
            Assert.Equal(2, sender.Calls.Count);
            Assert.Equal(new[] { "first", "second" }, sender.Events(1).Select(e => (string)e["message"]));
            sender.Answer(1, 202);
            Assert.Empty(store.Events);
        }

        [Fact]
        public void AnEventCaughtWhileSendingIsSentEvenIfTheSendFails()
        {
            var (reporter, sender, _, clock) = Make();
            reporter.Capture(Error("first"));
            clock.Advance(2);
            reporter.Pump();
            reporter.Capture(Error("during"));
            sender.Answer(0, 500);
            clock.Advance(2);
            reporter.Pump();
            Assert.Equal(2, sender.Calls.Count);
            Assert.Equal(2, sender.Events(1).Count);
        }

        [Fact]
        public void EventsCaughtWhileSendingAreKeptWhenTheBatchIsRemoved()
        {
            var (reporter, sender, store, clock) = Make();
            reporter.Capture(Error("first"));
            clock.Advance(2);
            reporter.Pump();
            reporter.Capture(Error("during"));
            sender.Answer(0, 202);
            Assert.Equal(new[] { "during" }, store.Events.Select(e => (string)e["message"]));
            reporter.Pump();
            Assert.Single(sender.Calls); // it keeps its own 2 second wait
            clock.Advance(2);
            reporter.Pump();
            Assert.Equal(2, sender.Calls.Count);
        }

        [Fact]
        public void ASenderThatThrowsCountsAsANetworkError()
        {
            var (reporter, sender, store, clock) = Make();
            sender.Throw = true;
            reporter.Capture(Error("x"));
            clock.Advance(2);
            reporter.Pump();
            Assert.False(reporter.Sending);
            Assert.Single(store.Events);
        }

        [Fact]
        public void ASecondAnswerToTheSameRequestIsIgnored()
        {
            var (reporter, sender, store, clock) = Make();
            reporter.Capture(Error("x"));
            clock.Advance(2);
            reporter.Pump();
            reporter.Capture(Error("y"));
            sender.Answer(0, 500);
            sender.Answer(0, 202);
            Assert.Equal(2, reporter.QueuedCount);
            reporter.Pump();
            Assert.Equal(2, store.Events.Count);
        }
        #endregion

        #region next start sends what is left
        [Fact]
        public void TheQueueFromLastRunIsSentAtOnceMarkedFromLastSession()
        {
            var (first, firstSender, store, _) = Make(withGame: false);
            first.Capture(Error("before the crash"));
            first.Capture(GameFuseErrorEvent.Crash("dying", false));
            first.Pump();
            Assert.Empty(firstSender.Calls);

            var (second, sender, _, _) = Make(store: store);
            second.Pump();
            Assert.Single(sender.Calls);
            var events = sender.Events(0);
            Assert.Equal(new[] { "before the crash", "dying" }, events.Select(e => (string)e["message"]));
            Assert.All(events, e => Assert.Equal(true, e["from_last_session"]));
            Assert.Equal("crash", events[1]["level"]);
            sender.Answer(0, 202);
            Assert.Empty(store.Events);
        }

        [Fact]
        public void EventsCaughtBeforeStartComeAfterTheOldOnes()
        {
            var store = new MemoryStore();
            var (old, _, _, _) = Make(withGame: false, store: store);
            old.Capture(Error("old"));
            old.Pump();

            var clock = new FakeClock();
            var sender = new FakeSender();
            var reporter = new GameFuseErrorReporter(sender, () => clock.Now) { Url = Url };
            reporter.SetGame("12", "tok");
            reporter.Capture(Error("new"));
            reporter.Start(store);
            reporter.Pump();
            var events = sender.Events(0);
            Assert.Equal(new[] { "old", "new" }, events.Select(e => (string)e["message"]));
            Assert.Equal(true, events[0]["from_last_session"]);
            Assert.Equal(false, events[1]["from_last_session"]);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"a\":1}")]
        [InlineData("[1, \"x\", {\"level\":\"error\"}]")]
        public void ABrokenSavedQueueIsSkipped(string json)
        {
            var (reporter, sender, store, clock) = Make(store: new MemoryStore { Json = json });
            Assert.Equal(0, reporter.QueuedCount);
            reporter.Capture(Error("fresh"));
            reporter.Pump();
            Assert.Single(store.Events);
            clock.Advance(2);
            reporter.Pump();
            Assert.Single(sender.Calls);
        }

        [Fact]
        public void TheFileStoreKeepsTheQueueOnDisk()
        {
            var folder = Path.Combine(Path.GetTempPath(), "gf-errors-" + Guid.NewGuid().ToString("N"));
            try
            {
                var path = Path.Combine(folder, "GameFuse", "pending-errors.json");
                var fileStore = new GameFuseErrorFileStore(path);
                Assert.Null(fileStore.Read());

                var reporter = new GameFuseErrorReporter(new FakeSender());
                reporter.Start(fileStore);
                reporter.Capture(Error("on disk \"quoted\" é"));
                reporter.Pump();
                Assert.True(File.Exists(path));

                var again = new GameFuseErrorReporter(new FakeSender());
                again.Start(new GameFuseErrorFileStore(path));
                var e = again.QueuedEvents.Single();
                Assert.Equal("on disk \"quoted\" é", e.Message);
                Assert.True(e.FromLastSession);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
        #endregion

        #region flood limits
        [Fact]
        public void AtMost30EventsAMinute()
        {
            var (reporter, _, _, clock) = Make(withGame: false);
            reporter.MaxQueued = 1000;
            int accepted = 0;
            for (int i = 0; i < 40; i++) if (reporter.Capture(Error("e" + i))) accepted++;
            Assert.Equal(30, accepted);

            clock.Advance(59);
            Assert.False(reporter.Capture(Error("still too soon")));
            clock.Advance(1.1);
            Assert.True(reporter.Capture(Error("a minute later")));
        }

        [Fact]
        public void TheSameTypeAndMessageAtMost5TimesAMinute()
        {
            var (reporter, _, _, clock) = Make(withGame: false);
            int accepted = 0;
            for (int i = 0; i < 8; i++) if (reporter.Capture(Error("same"))) accepted++;
            Assert.Equal(5, accepted);
            Assert.True(reporter.Capture(Error("same", "OtherType")));
            Assert.True(reporter.Capture(Error("different")));

            clock.Advance(61);
            Assert.True(reporter.Capture(Error("same")));
        }

        [Fact]
        public void CaptureFromManyThreadsAtOnceKeepsTheLimits()
        {
            var (reporter, _, store, _) = Make(withGame: false);
            reporter.MaxQueued = 1000;
            int accepted = 0;
            Parallel.For(0, 200, i =>
            {
                if (reporter.Capture(Error("t" + (i % 50)))) System.Threading.Interlocked.Increment(ref accepted);
            });
            Assert.Equal(30, accepted);
            reporter.Pump();
            Assert.Equal(30, store.Events.Count);
        }
        #endregion

        #region building events
        [Theory]
        [InlineData("NullReferenceException: Object reference not set to an instance of an object", "NullReferenceException", "Object reference not set to an instance of an object")]
        [InlineData("System.InvalidOperationException: Sequence contains no elements", "InvalidOperationException", "Sequence contains no elements")]
        [InlineData("MyGame.BossException: boss: broke", "BossException", "boss: broke")]
        [InlineData("ArgumentException", "ArgumentException", "ArgumentException")]
        [InlineData("something went wrong", null, "something went wrong")]
        public void LoggedExceptionsTakeTheTypeFromTheMessage(string condition, string type, string message)
        {
            var e = GameFuseErrorEvent.FromLog(condition, "Player.Update () (at Assets/Player.cs:10)\n", true);
            Assert.Equal("exception", e.Level);
            Assert.False(e.Handled);
            Assert.Equal(type, e.Type);
            Assert.Equal(message, e.Message);
            Assert.StartsWith("Player.Update", e.Stack);
        }

        [Fact]
        public void LoggedErrorsKeepTheWholeText()
        {
            var e = GameFuseErrorEvent.FromLog("Error: save failed", "", false);
            Assert.Equal("error", e.Level);
            Assert.Null(e.Type);
            Assert.Equal("Error: save failed", e.Message);
            Assert.Null(e.Stack);
            Assert.False(e.Handled);
        }

        [Fact]
        public void ExceptionsKeepTypeMessageAndStack()
        {
            Exception caught;
            try { throw new InvalidOperationException("bad state"); }
            catch (Exception ex) { caught = ex; }
            var e = GameFuseErrorEvent.FromException(caught, "error", true);
            Assert.Equal("InvalidOperationException", e.Type);
            Assert.Equal("bad state", e.Message);
            Assert.Contains(nameof(ExceptionsKeepTypeMessageAndStack), e.Stack);
            Assert.True(e.Handled);

            var task = GameFuseErrorEvent.FromException(new AggregateException(new TimeoutException("slow")), "exception", false);
            Assert.Equal("TimeoutException", task.Type);
            Assert.Equal("slow", task.Message);
            Assert.NotNull(task.Stack); // never thrown: where it was reported from
        }

        [Fact]
        public void FieldsAreCutToTheContractSizes()
        {
            var e = new GameFuseErrorEvent
            {
                Level = "weird",
                Type = new string('T', 300),
                Message = new string('m', 1500),
                Stack = new string('s', 20000),
                Os = new string('o', 300),
                Context = new Dictionary<string, object> { { "big", new string('x', 5000) } },
            };
            e.Normalize();
            Assert.Equal("error", e.Level);
            Assert.Equal(200, e.Type.Length);
            Assert.Equal(1000, e.Message.Length);
            Assert.Equal(16000, e.Stack.Length);
            Assert.Equal(200, e.Os.Length);
            Assert.Null(e.Context);
        }

        [Fact]
        public void ContextValuesJsonCannotWriteBecomeText()
        {
            var e = Error("x");
            e.Context = new Dictionary<string, object>
            {
                { "when", new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
                { "list", new[] { 1, 2 } },
                { "nested", new Dictionary<string, object> { { "guid", Guid.Empty } } },
            };
            e.Normalize();
            var json = GameFuseMultiplayerJson.Serialize(e.ToDictionary());
            var context = (Dictionary<string, object>)((Dictionary<string, object>)GameFuseMultiplayerJson.Parse(json))["context"];
            Assert.IsType<string>(context["when"]);
            Assert.Equal(new List<object> { 1L, 2L }, context["list"]);
            Assert.Equal(Guid.Empty.ToString(), ((Dictionary<string, object>)context["nested"])["guid"]);
        }

        [Fact]
        public void LastSessionEventsDoNotGetThisRunsPlayerOrScene()
        {
            var env = new GameFuseErrorEnvironment { Platform = "unity", UserId = 7, Scene = "Menu" };
            var e = GameFuseErrorEvent.Crash(GameFuseErrorCrashMarker.CrashMessage, true);
            env.Fill(e);
            Assert.Equal("unity", e.Platform);
            Assert.Null(e.UserId);
            Assert.Null(e.Context);
        }

        [Theory]
        [InlineData("https://gamefuse.co/api/v2", "https://gamefuse.co/api/v3/errors")]
        [InlineData("http://localhost/api/v2/", "http://localhost/api/v3/errors")]
        [InlineData("https://example.com", "https://example.com/api/v3/errors")]
        [InlineData(null, "https://gamefuse.co/api/v3/errors")]
        public void TheErrorsAddressComesFromTheBaseUrl(string baseUrl, string expected)
        {
            Assert.Equal(expected, GameFuseErrorReporter.ErrorsUrl(baseUrl));
        }

        [Fact]
        public void SdkVersionMatchesPackageJson()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "package.json"))) dir = dir.Parent;
            Assert.NotNull(dir);
            var package = (Dictionary<string, object>)GameFuseMultiplayerJson.Parse(File.ReadAllText(Path.Combine(dir.FullName, "package.json")));
            Assert.Equal(package["version"], GameFuseErrorReporter.SdkVersion);
        }
        #endregion

        #region crash marker
        [Fact]
        public void TheRunningMarkerReportsAnUncleanExitOnce()
        {
            var folder = Path.Combine(Path.GetTempPath(), "gf-marker-" + Guid.NewGuid().ToString("N"));
            var marker = Path.Combine(folder, "GameFuse", "running");
            try
            {
                Assert.False(GameFuseErrorCrashMarker.CheckAndSet(marker)); // first run
                GameFuseErrorCrashMarker.Clear(marker);                      // closed cleanly
                Assert.False(GameFuseErrorCrashMarker.CheckAndSet(marker));
                // killed: no Clear
                Assert.True(GameFuseErrorCrashMarker.CheckAndSet(marker));
                GameFuseErrorCrashMarker.Clear(marker);
                Assert.False(File.Exists(marker));
                GameFuseErrorCrashMarker.Clear(marker); // nothing there: no throw
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
        #endregion
            #region the same exception from two hooks
        [Fact]
        public void AnExceptionHeardByBothHooksIsReportedOnce()
        {
            var clock = new FakeClock();
            var dedupe = new GameFuseErrorDedupe(() => clock.Now);
            var thrown = new InvalidOperationException("bad state");
            var logged = GameFuseErrorEvent.FromLog("System.InvalidOperationException: bad state", "at X()", true);
            var logKey = new[] { GameFuseErrorDedupe.Key(logged.Type, logged.Message) };

            // Unity's log first, then .NET's event
            Assert.False(dedupe.IsDuplicate(logKey, true));
            Assert.True(dedupe.IsDuplicate(GameFuseErrorDedupe.Keys(thrown), false));

            // .NET's event first, then Unity's log (a task's AggregateException matches its inner one)
            Assert.False(dedupe.IsDuplicate(GameFuseErrorDedupe.Keys(new AggregateException(thrown)), false));
            Assert.True(dedupe.IsDuplicate(logKey, true));

            // the same hook twice is not a duplicate, and nothing matches after the window
            Assert.False(dedupe.IsDuplicate(logKey, true));
            Assert.False(dedupe.IsDuplicate(logKey, true));
            clock.Advance(6);
            Assert.False(dedupe.IsDuplicate(GameFuseErrorDedupe.Keys(thrown), false));
        }
        #endregion
    }
}
