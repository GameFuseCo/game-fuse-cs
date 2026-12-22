using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using GameFuse.Exceptions;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>The plain C# part of GameFuseFiles (Runtime/Files): addresses, the file key, the
    /// copies on the device and the errors, against a fake GameFuse. UnityWebRequest is not run here.</summary>
    public class FilesTests : IDisposable
    {
        #region fakes
        private const string Api = "https://api.test/api/v3";
        private const string FilesUrl = "https://files.test/_gamefuse/files/123";

        private class Sent
        {
            public string Url;
            public Dictionary<string, string> Headers;
            public int Timeout;
        }

        /// <summary>Answers like GameFuse does: the verify call gives the file key, and a file is
        /// given only with the right key in the gamefuse-file-key header.</summary>
        private class FakeGameFuse : IGameFuseFileHttp
        {
            public readonly List<Sent> Requests = new List<Sent>();
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public readonly Dictionary<string, string> ETags = new Dictionary<string, string>();
            public string Key = "gfk_0123456789abcdef0123456789abcdef";
            public bool Offline;
            public bool Throws;
            public long VerifyStatus = 200;
            public string VerifyBody;
            public Func<string, GameFuseFileHttpResponse> Instead; // answers a file request when set

            public int VerifyCalls { get { return Requests.Count(r => r.Url.StartsWith(Api)); } }
            public List<Sent> FileRequests { get { return Requests.Where(r => r.Url.StartsWith(FilesUrl)).ToList(); } }

            public Task<GameFuseFileHttpResponse> Get(string url, Dictionary<string, string> headers, int timeoutSeconds)
            {
                Requests.Add(new Sent { Url = url, Headers = new Dictionary<string, string>(headers), Timeout = timeoutSeconds });
                if (Throws) throw new InvalidOperationException("no network");
                if (Offline) return Task.FromResult(new GameFuseFileHttpResponse { Status = 0 });
                if (url.StartsWith(Api))
                {
                    var body = VerifyBody ?? "{\"id\":123,\"name\":\"Test\",\"files_url\":\"" + FilesUrl + "\",\"files_key\":\"" + Key + "\"}";
                    return Task.FromResult(new GameFuseFileHttpResponse { Status = VerifyStatus, Body = Encoding.UTF8.GetBytes(body) });
                }
                string sentKey;
                headers.TryGetValue("gamefuse-file-key", out sentKey);
                if (sentKey != Key) return Task.FromResult(new GameFuseFileHttpResponse { Status = 401 });
                var name = url.Substring(FilesUrl.Length + 1);
                if (Instead != null) return Task.FromResult(Instead(name));
                if (!Files.ContainsKey(name)) return Task.FromResult(new GameFuseFileHttpResponse { Status = 404 });
                string etag;
                ETags.TryGetValue(name, out etag);
                string known;
                if (etag != null && headers.TryGetValue("If-None-Match", out known) && known == etag)
                    return Task.FromResult(new GameFuseFileHttpResponse { Status = 304, ETag = etag });
                return Task.FromResult(new GameFuseFileHttpResponse { Status = 200, Body = Files[name], ETag = etag });
            }

            public void Put(string name, string content, string etag)
            {
                Files[name] = Encoding.UTF8.GetBytes(content);
                ETags[name] = etag;
            }
        }

        private readonly string root = Path.Combine(Path.GetTempPath(), "gf-files-" + Guid.NewGuid().ToString("N"));
        private readonly FakeGameFuse server = new FakeGameFuse();

        public void Dispose()
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }

        private GameFuseFileDownloader Downloader(string gameId = "123", string gameApiKey = "api-key")
        {
            return new GameFuseFileDownloader(server, Api, gameId, gameApiKey, root);
        }

        private static string Text(GameFuseFile file) { return Encoding.UTF8.GetString(file.Bytes); }
        #endregion

        #region in memory
        [Fact]
        public async Task DownloadInMemorySendsTheKeyHeaderAndGivesTheBytes()
        {
            server.Put("maps/forest.png", "forest", "\"v1\"");
            var file = await Downloader().Download("maps/forest.png", false);

            Assert.Equal("maps/forest.png", file.Path);
            Assert.Equal("forest", Text(file));
            Assert.Null(file.LocalPath);
            Assert.False(file.FromDevice);

            Assert.Equal(Api + "/games/verify?game_id=123&game_token=api-key", server.Requests[0].Url);
            var request = server.FileRequests.Single();
            Assert.Equal(FilesUrl + "/maps/forest.png", request.Url);
            Assert.Equal(server.Key, request.Headers["gamefuse-file-key"]);
            Assert.False(request.Headers.ContainsKey("If-None-Match"));
            Assert.False(Directory.Exists(root)); // nothing was written
        }

        [Fact]
        public async Task TheKeyIsFetchedOnceAndRemembered()
        {
            server.Put("a.txt", "a", "\"1\"");
            server.Put("b.txt", "b", "\"1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", false);
            await downloader.Download("b.txt", false);
            await downloader.GetUrl("a.txt");
            Assert.Equal(1, server.VerifyCalls);
        }

        [Fact]
        public async Task EachPartOfTheNameIsUrlEncoded()
        {
            server.Files["my%20maps/big%20forest%20%231%3F.png"] = new byte[] { 1, 2, 3 };
            var file = await Downloader().Download("my maps/big forest #1?.png", false);
            Assert.Equal(new byte[] { 1, 2, 3 }, file.Bytes);
            Assert.Equal(FilesUrl + "/my%20maps/big%20forest%20%231%3F.png", server.FileRequests.Single().Url);
        }

        [Fact]
        public async Task GetUrlHasTheKeyInTheAddress()
        {
            var url = await Downloader().GetUrl("bundles/level 1.bundle");
            Assert.Equal(FilesUrl + "/bundles/level%201.bundle?key=" + server.Key, url);
            Assert.Empty(server.FileRequests);
        }

        [Fact]
        public async Task TheDownloadTimeLimitIsPassedOn()
        {
            server.Put("a.txt", "a", "\"1\"");
            var downloader = Downloader();
            downloader.DownloadTimeoutSeconds = 45;
            await downloader.Download("a.txt", false);
            Assert.Equal(45, server.FileRequests.Single().Timeout);
        }
        #endregion

        #region on the device
        [Fact]
        public async Task ASavedCopyIsWrittenAndUsedAgainWhenTheFileDidNotChange()
        {
            server.Put("music/theme.ogg", "song v1", "\"v1\"");
            var downloader = Downloader();

            var first = await downloader.Download("music/theme.ogg", true);
            Assert.False(first.FromDevice);
            Assert.Equal(Path.Combine(Path.GetFullPath(root), "123", "music", "theme.ogg"), first.LocalPath);
            Assert.Equal("song v1", File.ReadAllText(first.LocalPath));
            Assert.Equal("song v1", Text(first));
            Assert.True(downloader.IsOnDevice("music/theme.ogg"));

            var second = await downloader.Download("music/theme.ogg", true);
            Assert.True(second.FromDevice);
            Assert.Equal(first.LocalPath, second.LocalPath);
            Assert.Equal("song v1", Text(second));
            Assert.Equal("\"v1\"", server.FileRequests[1].Headers["If-None-Match"]);

            // Only whole files are in the game's folder: no version files, nothing half written.
            Assert.Equal(new[] { first.LocalPath }, Directory.GetFiles(Path.Combine(root, "123"), "*", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(Path.Combine(root, "123.info"), "*.part-*", SearchOption.AllDirectories));
        }

        [Fact]
        public async Task ANewDownloaderUsesTheCopyAnEarlierRunSaved()
        {
            server.Put("a.txt", "one", "\"v1\"");
            await Downloader().Download("a.txt", true);
            var file = await Downloader().Download("a.txt", true);
            Assert.True(file.FromDevice);
            Assert.Equal("one", Text(file));
        }

        [Fact]
        public async Task AChangedFileReplacesTheSavedCopy()
        {
            server.Put("a.txt", "one", "\"v1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", true);

            server.Put("a.txt", "two, and longer", "\"v2\"");
            var changed = await downloader.Download("a.txt", true);
            Assert.False(changed.FromDevice);
            Assert.Equal("two, and longer", Text(changed));
            Assert.Equal("two, and longer", File.ReadAllText(changed.LocalPath));

            var again = await downloader.Download("a.txt", true);
            Assert.True(again.FromDevice);
            Assert.Equal("\"v2\"", server.FileRequests[2].Headers["If-None-Match"]);
            Assert.Equal("two, and longer", Text(again));
        }

        [Fact]
        public async Task DownloadInMemoryDoesNotUseOrChangeTheSavedCopy()
        {
            server.Put("a.txt", "one", "\"v1\"");
            var downloader = Downloader();
            var saved = await downloader.Download("a.txt", true);
            server.Put("a.txt", "two", "\"v2\"");

            var memory = await downloader.Download("a.txt", false);
            Assert.Equal("two", Text(memory));
            Assert.Null(memory.LocalPath);
            Assert.False(server.FileRequests[1].Headers.ContainsKey("If-None-Match"));
            Assert.Equal("one", File.ReadAllText(saved.LocalPath));
        }

        [Fact]
        public async Task OfflineUsesTheSavedCopy()
        {
            server.Put("a.txt", "one", "\"v1\"");
            await Downloader().Download("a.txt", true);

            server.Offline = true;
            var sameRun = Downloader();
            var file = await sameRun.Download("a.txt", true); // a fresh start with no key yet
            Assert.True(file.FromDevice);
            Assert.Equal("one", Text(file));

            server.Offline = false;
            server.Throws = true; // a sender that throws counts as offline too
            Assert.Equal("one", Text(await Downloader().Download("a.txt", true)));
        }

        [Fact]
        public async Task OfflineWithNoSavedCopyFailsClearly()
        {
            server.Offline = true;
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", true));
            Assert.Contains("Could not reach GameFuse", e.Message);

            server.Offline = false;
            server.Instead = _ => new GameFuseFileHttpResponse { Status = 0 };
            e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Contains("Could not reach GameFuse to download the game file 'a.txt'", e.Message);
        }

        [Theory]
        [InlineData(429)]
        [InlineData(500)]
        [InlineData(503)]
        public async Task ABusyServerUsesTheSavedCopy(int status)
        {
            server.Put("a.txt", "one", "\"v1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", true);

            server.Instead = _ => new GameFuseFileHttpResponse { Status = status, RetryAfter = "30" };
            var file = await downloader.Download("a.txt", true);
            Assert.True(file.FromDevice);
            Assert.Equal("one", Text(file));

            // Without a copy on the device the same answer is an error.
            await Assert.ThrowsAsync<GameFuseApiException>(() => downloader.Download("a.txt", false));
        }

        [Fact]
        public async Task AMissingFileIsAnErrorEvenWithASavedCopy()
        {
            server.Put("a.txt", "one", "\"v1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", true);
            server.Files.Remove("a.txt");
            await Assert.ThrowsAsync<GameFuseNotFoundException>(() => downloader.Download("a.txt", true));
        }

        [Fact]
        public async Task ASavedCopyThatWasRemovedIsDownloadedAgain()
        {
            server.Put("a.txt", "one", "\"v1\"");
            var downloader = Downloader();
            var first = await downloader.Download("a.txt", true);
            // "Not changed" for a file that is no longer there: ask again without the version.
            var calls = 0;
            server.Instead = name =>
            {
                calls++;
                if (calls == 1) { File.Delete(first.LocalPath); return new GameFuseFileHttpResponse { Status = 304 }; }
                return new GameFuseFileHttpResponse { Status = 200, Body = Encoding.UTF8.GetBytes("one"), ETag = "\"v1\"" };
            };
            var file = await downloader.Download("a.txt", true);
            Assert.False(file.FromDevice);
            Assert.Equal("one", File.ReadAllText(file.LocalPath));
            Assert.False(server.FileRequests.Last().Headers.ContainsKey("If-None-Match"));
        }

        [Fact]
        public async Task DeleteAndClearRemoveTheCopies()
        {
            server.Put("a.txt", "a", "\"1\"");
            server.Put("maps/b.txt", "b", "\"1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", true);
            await downloader.Download("maps/b.txt", true);

            Assert.True(downloader.DeleteFromDevice("a.txt"));
            Assert.False(downloader.IsOnDevice("a.txt"));
            Assert.False(downloader.DeleteFromDevice("a.txt")); // nothing left to remove
            Assert.True(downloader.IsOnDevice("maps/b.txt"));

            // A removed copy is downloaded whole again, not answered with "not changed".
            var again = await downloader.Download("a.txt", true);
            Assert.False(again.FromDevice);
            Assert.False(server.FileRequests.Last().Headers.ContainsKey("If-None-Match"));

            downloader.ClearDevice();
            Assert.False(downloader.IsOnDevice("a.txt"));
            Assert.False(downloader.IsOnDevice("maps/b.txt"));
            Assert.False(Directory.Exists(Path.Combine(root, "123")));
            Assert.False(Directory.Exists(Path.Combine(root, "123.info")));
            downloader.ClearDevice(); // twice is fine
        }

        [Fact]
        public async Task EachGameHasItsOwnFolder()
        {
            server.Put("a.txt", "a", "\"1\"");
            await Downloader("123").Download("a.txt", true);
            Assert.False(Downloader("456").IsOnDevice("a.txt"));
            Downloader("456").ClearDevice();
            Assert.True(Downloader("123").IsOnDevice("a.txt"));
        }

        [Fact]
        public async Task WithNoFolderTheFileStillComesBackInMemory()
        {
            server.Put("a.txt", "a", "\"1\"");
            var downloader = new GameFuseFileDownloader(server, Api, "123", "api-key", null);
            var file = await downloader.Download("a.txt", true);
            Assert.Equal("a", Text(file));
            Assert.Null(file.LocalPath);
            Assert.False(downloader.IsOnDevice("a.txt"));
        }
        #endregion

        #region the file key
        [Fact]
        public async Task ARefusedKeyIsFetchedAgainOnceAndThenWorks()
        {
            server.Put("a.txt", "a", "\"1\"");
            var downloader = Downloader();
            await downloader.Download("a.txt", false);

            server.Key = "gfk_ffffffffffffffffffffffffffffffff"; // the developer made a new key
            var file = await downloader.Download("a.txt", false);
            Assert.Equal("a", Text(file));
            Assert.Equal(2, server.VerifyCalls);
            Assert.Equal(server.Key, server.FileRequests.Last().Headers["gamefuse-file-key"]);

            await downloader.Download("a.txt", false); // the new key is remembered
            Assert.Equal(2, server.VerifyCalls);
        }

        [Fact]
        public async Task AKeyThatIsStillRefusedFailsClearlyAfterOneRetry()
        {
            server.Instead = _ => new GameFuseFileHttpResponse { Status = 401 };
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Equal(HttpStatusCode.Unauthorized, e.StatusCode);
            Assert.Contains("did not accept this game's file key", e.Message);
            Assert.Equal(2, server.VerifyCalls);
            Assert.Equal(2, server.FileRequests.Count);
        }

        [Fact]
        public async Task AWrongGameIdOrApiKeyFailsClearly()
        {
            server.VerifyStatus = 401;
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Equal(HttpStatusCode.Unauthorized, e.StatusCode);
            Assert.Contains("does not know this Game ID and API key", e.Message);
            Assert.Empty(server.FileRequests);
        }

        [Fact]
        public async Task AServerWithNoFileKeyFailsClearlyAndIsAskedAgainNextTime()
        {
            server.VerifyBody = "{\"id\":123,\"name\":\"Test\"}"; // an older server
            var downloader = Downloader();
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => downloader.Download("a.txt", false));
            Assert.Contains("did not give a file key", e.Message);

            server.VerifyBody = null;
            server.Put("a.txt", "a", "\"1\"");
            Assert.Equal("a", Text(await downloader.Download("a.txt", false)));
        }

        [Theory]
        [InlineData("", "api-key")]
        [InlineData(null, "api-key")]
        [InlineData("123", "")]
        [InlineData("123", null)]
        public async Task WithoutGameIdOrApiKeyNothingIsSent(string gameId, string gameApiKey)
        {
            var downloader = Downloader(gameId, gameApiKey);
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => downloader.Download("a.txt", true));
            Assert.Contains("Set your Game ID and API key", e.Message);
            await Assert.ThrowsAsync<GameFuseApiException>(() => downloader.GetUrl("a.txt"));
            Assert.Throws<GameFuseApiException>(() => downloader.IsOnDevice("a.txt"));
            Assert.Throws<GameFuseApiException>(() => downloader.DeleteFromDevice("a.txt"));
            Assert.Throws<GameFuseApiException>(() => downloader.ClearDevice());
            Assert.Empty(server.Requests);
            Assert.False(Directory.Exists(root));
        }
        #endregion

        #region errors
        [Fact]
        public async Task AMissingFileSaysSo()
        {
            var e = await Assert.ThrowsAsync<GameFuseNotFoundException>(() => Downloader().Download("maps/nope.png", false));
            Assert.Equal(HttpStatusCode.NotFound, e.StatusCode);
            Assert.Contains("There is no game file named 'maps/nope.png'", e.Message);
        }

        [Fact]
        public async Task AFileTakenOfflineSaysSo()
        {
            server.Instead = _ => new GameFuseFileHttpResponse { Status = 410 };
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Equal(HttpStatusCode.Gone, e.StatusCode);
            Assert.Contains("taken offline", e.Message);
        }

        [Fact]
        public async Task ADownloadLimitSaysWhenToTryAgain()
        {
            server.Instead = _ => new GameFuseFileHttpResponse { Status = 429, RetryAfter = "120" };
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Equal(429, (int)e.StatusCode);
            Assert.Contains("Too many game file downloads", e.Message);
            Assert.Contains("Try again in 120 seconds.", e.Message);

            server.Instead = _ => new GameFuseFileHttpResponse { Status = 429 };
            e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Contains("Try again later.", e.Message);
        }

        [Fact]
        public async Task AServerErrorSaysTheStatus()
        {
            server.Instead = _ => new GameFuseFileHttpResponse { Status = 503 };
            var e = await Assert.ThrowsAsync<GameFuseApiException>(() => Downloader().Download("a.txt", false));
            Assert.Equal(503, (int)e.StatusCode);
            Assert.Contains("GameFuse answered 503", e.Message);
        }
        #endregion

        #region unsafe names
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("../secret.txt")]
        [InlineData("maps/../../secret.txt")]
        [InlineData("maps/..")]
        [InlineData("./a.txt")]
        [InlineData("maps\\a.txt")]
        [InlineData("..\\secret.txt")]
        [InlineData("/etc/passwd")]
        [InlineData("maps//a.txt")]
        [InlineData("maps/")]
        [InlineData("maps/a\n.txt")]
        [InlineData("a\0.txt")]
        public async Task UnsafeNamesAreRefusedBeforeAnyRequestOrDiskAccess(string path)
        {
            var downloader = Downloader();
            await Assert.ThrowsAnyAsync<ArgumentException>(() => downloader.Download(path, true));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => downloader.Download(path, false));
            await Assert.ThrowsAnyAsync<ArgumentException>(() => downloader.GetUrl(path));
            Assert.ThrowsAny<ArgumentException>(() => downloader.IsOnDevice(path));
            Assert.ThrowsAny<ArgumentException>(() => downloader.DeleteFromDevice(path));
            Assert.Empty(server.Requests);
            Assert.False(Directory.Exists(root));
        }

        [Theory]
        [InlineData("a..b/c.txt")]
        [InlineData("maps/.hidden")]
        [InlineData("maps/forest v2 (final).png")]
        public async Task NamesWithDotsInsideArePlainNames(string path)
        {
            server.Files[GameFuseFileDownloader.EncodePath(path)] = new byte[] { 7 };
            var file = await Downloader().Download(path, true);
            Assert.Equal(new byte[] { 7 }, file.Bytes);
            Assert.StartsWith(Path.Combine(Path.GetFullPath(root), "123") + Path.DirectorySeparatorChar, file.LocalPath);
        }

        [Fact]
        public void AGameIdThatIsNotAFolderNameStoresNothing()
        {
            var downloader = new GameFuseFileDownloader(server, Api, "../123", "api-key", root);
            Assert.False(downloader.IsOnDevice("a.txt"));
            downloader.ClearDevice();
            Assert.False(Directory.Exists(root));
        }
        #endregion
    }
}
