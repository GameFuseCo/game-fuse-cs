using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GameFuse.Exceptions;
using GameFuse.Models.Shared;
using GameFuse.Services;
using GameFuse.Transport;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>The Steam calls as the services make them: AuthService.SignInWithSteamAsync,
    /// AuthService.LinkSteamAsync and FriendService.GetSteamFriendsAsync run against a transport that
    /// answers from memory. It is an ApiTransport, the class UnityWebRequestTransport is built on, so
    /// the HTTP method, the path, the JSON body, the headers and the rules for sending again are the
    /// real ones; only the UnityWebRequest part is left out.</summary>
    public class SteamServiceTests
    {
        #region a transport that answers from memory
        private class Sent
        {
            public string Method;
            public string Path;
            public string Json;
            public Dictionary<string, string> Headers;

            public JObject Body => Json == null ? null : JObject.Parse(Json);
        }

        /// <summary>Gives the answers in order (the last one again when they run out) and keeps what was sent.</summary>
        private class FakeTransport : ApiTransport
        {
            private readonly Queue<ApiRawResponse> answers = new Queue<ApiRawResponse>();
            private ApiRawResponse last;
            public readonly List<Sent> Requests = new List<Sent>();
            public readonly List<int> Waits = new List<int>();

            /// <summary>When set, a request stays on its way until this is completed.</summary>
            public TaskCompletionSource<bool> Hold;

            public FakeTransport(int maxRetryAttempts = 3) : base(maxRetryAttempts) { }

            public FakeTransport Answers(long status, string body, string retryAfter = null)
            {
                answers.Enqueue(new ApiRawResponse { StatusCode = status, Body = body, RetryAfter = retryAfter });
                return this;
            }

            public FakeTransport NoAnswer(string error, bool neverSent = false)
            {
                answers.Enqueue(new ApiRawResponse { NoResponse = true, NeverSent = neverSent, Error = error });
                return this;
            }

            public FakeTransport SignedInWith(string token)
            {
                SetAuthHeaderProvider(() => new Dictionary<string, string> { ["authentication-token"] = token });
                return this;
            }

            internal override async Task<ApiRawResponse> SendOnceAsync(string method, string path, string jsonBody, Dictionary<string, string> headers, CancellationToken cancellationToken)
            {
                Requests.Add(new Sent { Method = method, Path = path, Json = jsonBody, Headers = headers });
                if (answers.Count > 0) last = answers.Dequeue();
                ApiRawResponse answer = last;
                if (Hold != null) await Hold.Task;
                return answer;
            }

            internal override Task WaitBeforeRetryAsync(int retryCount, CancellationToken cancellationToken)
            {
                Waits.Add(retryCount);
                return Task.CompletedTask;
            }
        }

        private static string Error(string text, string code)
        {
            return "{\"error\":\"" + text + "\",\"code\":\"" + code + "\"}";
        }

        // The full sign-in answer, as POST /api/v3/sessions gives it, with the Steam fields.
        private const string FullSignInAnswer =
            "{\"id\":5,\"username\":\"gabe\",\"credits\":120,\"score\":7,\"email\":\"\",\"display_email\":\"\",\"is_new_user\":false," +
            "\"last_login\":\"2026-12-28T10:00:00.000Z\",\"number_of_logins\":4,\"authentication_token\":\"tok123\"," +
            "\"events_total\":9,\"events_current_month\":2,\"game_sessions_total\":3,\"game_sessions_current_month\":1," +
            "\"steam_id\":\"76561197960287930\",\"steam_name\":\"Gabe\",\"steam_avatar_url\":\"https://avatars.example.com/gabe_full.jpg\"," +
            "\"game_user_attributes\":[{\"id\":1,\"key\":\"level\",\"value\":\"12\"}]," +
            "\"game_user_store_items\":[]," +
            "\"friends\":[{\"id\":8,\"username\":\"alyx\",\"credits\":3,\"score\":40,\"steam_name\":\"Alyx\",\"steam_avatar_url\":\"https://avatars.example.com/alyx.jpg\"},{\"id\":10,\"username\":\"plain\",\"credits\":0,\"score\":0}]," +
            "\"outgoing_friend_requests\":[],\"incoming_friend_requests\":[]," +
            "\"groups\":[],\"group_join_requests\":[],\"group_invites\":[]}";

        private const string LinkedUserAnswer =
            "{\"id\":6,\"username\":\"eli\",\"credits\":10,\"score\":2,\"email\":\"eli@example.com\"," +
            "\"steam_id\":\"76561197960265733\",\"steam_name\":\"Eli\",\"steam_avatar_url\":\"https://avatars.example.com/eli.jpg\"}";

        private const string TwoSteamFriends =
            "{\"steam_friends\":[" +
            "{\"id\":8,\"username\":\"alyx\",\"credits\":3,\"score\":40,\"steam_id\":\"76561197960265731\",\"steam_name\":\"Alyx\",\"steam_avatar_url\":\"https://avatars.example.com/alyx.jpg\"}," +
            "{\"id\":9,\"username\":\"barney\",\"credits\":0,\"score\":0,\"steam_id\":\"76561197960265732\",\"steam_name\":\"Barney\",\"steam_avatar_url\":null}]," +
            "\"steam_friends_private\":false,\"steam_friends_unavailable\":null}";

        private const string NoSteamFriends = "{\"steam_friends\":[],\"steam_friends_private\":false,\"steam_friends_unavailable\":null}";

        /// <summary>A FriendService with a clock the test moves.</summary>
        private static FriendService FriendsWithClock(FakeTransport transport, out Action<double> moveSeconds)
        {
            TimeSpan now = TimeSpan.FromHours(1);
            var service = new FriendService(transport);
            service.Clock = () => now;
            moveSeconds = seconds => now += TimeSpan.FromSeconds(seconds);
            return service;
        }
        #endregion

        #region sign in with Steam
        [Fact]
        public async Task SignInPostsTheTicketAndTheGameToUsersSteam()
        {
            var transport = new FakeTransport().Answers(200, FullSignInAnswer);

            User user = await new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key");

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("POST", sent.Method);
            Assert.Equal("users/steam", sent.Path);
            Assert.Equal("14ab", (string)sent.Body["ticket"]);
            Assert.Equal("9402", (string)sent.Body["game_id"]);
            Assert.Equal("key", (string)sent.Body["game_token"]);
            Assert.False(sent.Body.ContainsKey("identity"));
            Assert.Equal(3, sent.Body.Count);
            // Nobody is signed in yet: no sign-in header.
            Assert.False(sent.Headers.ContainsKey("authentication-token"));
            Assert.Equal("gabe", user.Username);
        }

        [Fact]
        public async Task SignInSendsTheIdentityWhenOneIsGiven()
        {
            var transport = new FakeTransport().Answers(200, FullSignInAnswer);

            await new AuthService(transport).SignInWithSteamAsync("14ab", "mygame", "9402", "key");

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("mygame", (string)sent.Body["identity"]);
            Assert.Equal(4, sent.Body.Count);
        }

        [Fact]
        public async Task SignInGivesThePlayersFullData()
        {
            var transport = new FakeTransport().Answers(200, FullSignInAnswer);

            User user = await new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key");

            Assert.Equal(5, user.Id);
            Assert.Equal(120, user.Credits);
            Assert.Equal(7, user.Score);
            Assert.Equal("", user.Email);
            Assert.Equal(4, user.NumberOfLogins);
            Assert.Equal("tok123", user.AuthenticationToken);
            Assert.Equal("76561197960287930", user.SteamId);
            Assert.Equal("Gabe", user.SteamName);
            Assert.True(user.IsSteamUser);
            UserAttribute level = Assert.Single(user.GameUserAttributes);
            Assert.Equal("level", level.Key);
            Assert.Equal("12", level.Value);
            Assert.Empty(user.GameUserStoreItems);
            Assert.Equal(2, user.Friends.Count);
            Assert.Null(user.Friends[0].SteamId);
            Assert.Equal("Alyx", user.Friends[0].SteamName);
            Assert.True(user.Friends[0].IsSteamUser);
            Assert.False(user.Friends[1].IsSteamUser);
            Assert.Empty(user.Groups);
        }

        [Fact]
        public async Task SignInWithNoTicketSendsNothing()
        {
            var transport = new FakeTransport().Answers(200, FullSignInAnswer);
            var service = new AuthService(transport);

            await Assert.ThrowsAsync<ArgumentNullException>(() => service.SignInWithSteamAsync("", null, "9402", "key"));
            await Assert.ThrowsAsync<ArgumentNullException>(() => service.SignInWithSteamAsync(null, null, "9402", "key"));
            await Assert.ThrowsAsync<ArgumentNullException>(() => service.SignInWithSteamAsync("14ab", null, "", "key"));
            await Assert.ThrowsAsync<ArgumentNullException>(() => service.SignInWithSteamAsync("14ab", null, "9402", ""));
            Assert.Empty(transport.Requests);
        }

        [Theory]
        [InlineData(404, "game_not_found", "Game not found")]
        [InlineData(402, "game_disabled", "This game is disabled")]
        [InlineData(422, "steam_not_set_up", "Steam is not set up for this game")]
        [InlineData(422, "steam_bad_ticket_format", "The ticket must be hex text")]
        [InlineData(422, "steam_bad_identity", "The identity is not one Steam takes")]
        [InlineData(422, "steam_key_refused", "Steam refused this game's Web API key")]
        [InlineData(401, "steam_ticket_refused", "Steam refused the ticket")]
        [InlineData(401, "steam_ticket_reused", "This ticket was used before")]
        [InlineData(503, "steam_busy", "Too many Steam calls are running")]
        [InlineData(503, "steam_unavailable", "Steam could not be reached")]
        public async Task ARefusedSignInCarriesTheServersTextAndCode(int status, string code, string text)
        {
            var transport = new FakeTransport().Answers(status, Error(text, code));

            GameFuseApiException error = await Assert.ThrowsAnyAsync<GameFuseApiException>(
                () => new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key"));

            Assert.Equal(text, error.Message);
            Assert.Equal(code, error.ApiErrorCode);
            Assert.Equal((HttpStatusCode)status, error.StatusCode);
            Assert.Equal(Error(text, code), error.ResponseBody);
            // A sign-in is a POST: it is sent one time.
            Assert.Single(transport.Requests);
            Assert.Empty(transport.Waits);
        }

        [Fact]
        public async Task ARefusedTicketIsANotSignedInErrorWithTheCode()
        {
            var transport = new FakeTransport().Answers(401, Error("Steam refused the ticket", "steam_ticket_refused"));

            var error = await Assert.ThrowsAsync<GameFuseNotAuthenticatedException>(
                () => new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key"));

            Assert.Equal("steam_ticket_refused", error.ApiErrorCode);
            Assert.Equal(GameFuseSteam.ErrorCodes.SteamTicketRefused, error.ApiErrorCode);
            Assert.Equal("Steam refused the ticket", error.Message);
        }

        [Fact]
        public async Task AWrongGameIsANotFoundErrorWithTheServersTextAndCode()
        {
            var transport = new FakeTransport().Answers(404, Error("Game not found", "game_not_found"));

            var error = await Assert.ThrowsAsync<GameFuseNotFoundException>(
                () => new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key"));

            Assert.Equal("Game not found", error.Message);
            Assert.Equal("game_not_found", error.ApiErrorCode);
        }

        [Fact]
        public async Task WhenSteamIsBusyTheSecondsToWaitAreGiven()
        {
            var transport = new FakeTransport().Answers(503, Error("Too many Steam calls are running", "steam_busy"), "7");

            GameFuseApiException error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key"));

            Assert.Equal(7, error.RetryAfterSeconds);
            Assert.Equal("steam_busy", error.ApiErrorCode);
        }

        [Fact]
        public async Task TooManySignInsGivesThePlainText()
        {
            var transport = new FakeTransport().Answers(429, "Too many requests. Try again later.");

            GameFuseApiException error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key"));

            Assert.Equal("Too many requests. Try again later.", error.Message);
            Assert.Equal((HttpStatusCode)429, error.StatusCode);
            Assert.Null(error.ApiErrorCode);
        }
        #endregion

        #region link a Steam account
        [Fact]
        public async Task LinkPostsTheTicketToUsersSteamLinkAsTheSignedInPlayer()
        {
            var transport = new FakeTransport().SignedInWith("tok-eli").Answers(200, LinkedUserAnswer);

            User user = await new AuthService(transport).LinkSteamAsync("14ab");

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("POST", sent.Method);
            Assert.Equal("users/steam/link", sent.Path);
            Assert.Equal("14ab", (string)sent.Body["ticket"]);
            Assert.Single(sent.Body); // no identity, and no game_id or game_token: the header says who
            Assert.Equal("tok-eli", sent.Headers["authentication-token"]);

            Assert.Equal(6, user.Id);
            Assert.Equal("eli@example.com", user.Email);
            Assert.Equal("76561197960265733", user.SteamId);
            Assert.Equal("Eli", user.SteamName);
            Assert.Equal("https://avatars.example.com/eli.jpg", user.SteamAvatarUrl);
            Assert.True(user.IsSteamUser);
        }

        [Fact]
        public async Task LinkSendsTheIdentityWhenOneIsGiven()
        {
            var transport = new FakeTransport().SignedInWith("tok-eli").Answers(200, LinkedUserAnswer);

            await new AuthService(transport).LinkSteamAsync("14ab", "mygame");

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("mygame", (string)sent.Body["identity"]);
            Assert.Equal(2, sent.Body.Count);
        }

        [Fact]
        public async Task LinkWithNoTicketSendsNothing()
        {
            var transport = new FakeTransport().SignedInWith("tok-eli").Answers(200, LinkedUserAnswer);

            await Assert.ThrowsAsync<ArgumentNullException>(() => new AuthService(transport).LinkSteamAsync(""));
            Assert.Empty(transport.Requests);
        }

        [Theory]
        [InlineData(409, "steam_already_linked", "That Steam account already has a player in this game")]
        [InlineData(409, "player_already_linked", "This player is linked to another Steam account")]
        [InlineData(422, "steam_not_set_up", "Steam is not set up for this game")]
        [InlineData(422, "steam_key_refused", "Steam refused this game's Web API key")]
        [InlineData(401, "steam_ticket_refused", "Steam refused the ticket")]
        [InlineData(503, "steam_unavailable", "Steam could not be reached")]
        public async Task ARefusedLinkCarriesTheServersTextAndCode(int status, string code, string text)
        {
            var transport = new FakeTransport().SignedInWith("tok-eli").Answers(status, Error(text, code));

            GameFuseApiException error = await Assert.ThrowsAnyAsync<GameFuseApiException>(
                () => new AuthService(transport).LinkSteamAsync("14ab"));

            Assert.Equal(text, error.Message);
            Assert.Equal(code, error.ApiErrorCode);
            Assert.Equal((HttpStatusCode)status, error.StatusCode);
            Assert.Single(transport.Requests);
            Assert.Empty(transport.Waits);
        }

        [Fact]
        public async Task LinkIsNotSentAgainEvenWhenItNeverLeft()
        {
            // An ordinary POST is sent again when it is certain it never reached the server. Link is not.
            var transport = new FakeTransport().SignedInWith("tok-eli").NoAnswer("Cannot resolve destination host", neverSent: true).Answers(200, LinkedUserAnswer);

            await Assert.ThrowsAsync<GameFuseApiException>(() => new AuthService(transport).LinkSteamAsync("14ab"));

            Assert.Single(transport.Requests);
            Assert.Empty(transport.Waits);
        }

        [Fact]
        public async Task AnOrdinaryPostThatNeverLeftIsSentAgain()
        {
            // The same transport does send again without NoRetry: sign in with Steam is an ordinary POST.
            var transport = new FakeTransport().NoAnswer("Cannot resolve destination host", neverSent: true).Answers(200, FullSignInAnswer);

            User user = await new AuthService(transport).SignInWithSteamAsync("14ab", null, "9402", "key");

            Assert.Equal(2, transport.Requests.Count);
            Assert.Equal("gabe", user.Username);
        }
        #endregion

        #region Steam friends: the request
        [Fact]
        public async Task SteamFriendsIsAGetOfSteamFriendsAsTheSignedInPlayer()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends);

            SteamFriendsResponse answer = await new FriendService(transport).GetSteamFriendsAsync();

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("GET", sent.Method);
            Assert.Equal("steam_friends", sent.Path);
            Assert.Null(sent.Json);
            Assert.Equal("tok123", sent.Headers["authentication-token"]);

            Assert.Equal(2, answer.SteamFriends.Count);
            Assert.Equal("76561197960265731", answer.SteamFriends[0].SteamId);
            Assert.Equal("Alyx", answer.SteamFriends[0].SteamName);
            Assert.Null(answer.SteamFriendsUnavailable);
            Assert.False(answer.SteamFriendsPrivate);
        }

        [Theory]
        [InlineData("not_steam_player")]
        [InlineData("steam_not_set_up")]
        public async Task SteamFriendsSaysWhyThereIsNoList(string why)
        {
            var transport = new FakeTransport().SignedInWith("tok123")
                .Answers(200, "{\"steam_friends\":[],\"steam_friends_private\":false,\"steam_friends_unavailable\":\"" + why + "\"}");

            SteamFriendsResponse answer = await new FriendService(transport).GetSteamFriendsAsync();

            Assert.Equal(why, answer.SteamFriendsUnavailable);
            Assert.Empty(answer.SteamFriends);
        }

        [Fact]
        public async Task AnEmptyAnswerGivesAnEmptyList()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, "");

            SteamFriendsResponse answer = await new FriendService(transport).GetSteamFriendsAsync();

            Assert.NotNull(answer);
            Assert.Empty(answer.SteamFriends);
        }

        [Theory]
        [InlineData("steam_busy")]
        [InlineData("steam_unavailable")]
        public async Task SteamFriendsIsNotSentAgainAfter503(string code)
        {
            var transport = new FakeTransport(maxRetryAttempts: 3).SignedInWith("tok123")
                .Answers(503, Error("Steam could not be reached", code), "30")
                .Answers(200, TwoSteamFriends);

            GameFuseApiException error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => new FriendService(transport).GetSteamFriendsAsync());

            Assert.Single(transport.Requests);
            Assert.Empty(transport.Waits);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
            Assert.Equal(code, error.ApiErrorCode);
            Assert.Equal("Steam could not be reached", error.Message);
            Assert.Equal(30, error.RetryAfterSeconds);
        }

        [Fact]
        public async Task AnOrdinaryGetIsSentAgainAfter503()
        {
            // The same transport does send other GETs again: three more times, then it gives up.
            var transport = new FakeTransport(maxRetryAttempts: 3).SignedInWith("tok123").Answers(503, Error("Down", "down"));

            await Assert.ThrowsAsync<GameFuseApiException>(() => new FriendService(transport).GetFriendsListAsync(CancellationToken.None));

            Assert.Equal(4, transport.Requests.Count);
            Assert.Equal(new[] { 1, 2, 3 }, transport.Waits);
            Assert.All(transport.Requests, sent => Assert.Equal("friends", sent.Path));
        }

        [Fact]
        public async Task SteamFriendsIsNotSentAgainWhenNoAnswerCame()
        {
            var transport = new FakeTransport().SignedInWith("tok123").NoAnswer("Request timeout").Answers(200, TwoSteamFriends);

            await Assert.ThrowsAsync<GameFuseApiException>(() => new FriendService(transport).GetSteamFriendsAsync());

            Assert.Single(transport.Requests);
        }

        [Fact]
        public async Task ARefusedKeyForSteamFriendsCarriesTheCode()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(422, Error("Steam refused this game's Web API key", "steam_key_refused"));

            GameFuseApiException error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => new FriendService(transport).GetSteamFriendsAsync());

            Assert.Equal((HttpStatusCode)422, error.StatusCode);
            Assert.Equal(GameFuseSteam.ErrorCodes.SteamKeyRefused, error.ApiErrorCode);
            Assert.Equal("Steam refused this game's Web API key", error.Message);
        }

        [Fact]
        public async Task TooManySteamFriendsCallsGivesThePlainText()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(429, "Too many requests. Try again later.").Answers(200, TwoSteamFriends);

            GameFuseApiException error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => new FriendService(transport).GetSteamFriendsAsync());

            Assert.Equal((HttpStatusCode)429, error.StatusCode);
            Assert.Equal("Too many requests. Try again later.", error.Message);
            Assert.Null(error.ApiErrorCode);
            Assert.Single(transport.Requests);
        }
        #endregion

        #region Steam friends: the answer is kept for 60 seconds
        [Fact]
        public void TheAnswerIsKeptFor60Seconds()
        {
            Assert.Equal(TimeSpan.FromSeconds(60), FriendService.SteamFriendsCacheTime);
        }

        [Fact]
        public async Task ASecondCallWithin60SecondsAsksNothing()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            SteamFriendsResponse first = await service.GetSteamFriendsAsync();
            move(59.9);
            SteamFriendsResponse second = await service.GetSteamFriendsAsync();

            Assert.Single(transport.Requests);
            Assert.Same(first, second);
            Assert.Equal(2, second.SteamFriends.Count);
        }

        [Fact]
        public async Task After60SecondsGameFuseIsAskedAgain()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            await service.GetSteamFriendsAsync();
            move(60);
            SteamFriendsResponse second = await service.GetSteamFriendsAsync();

            Assert.Equal(2, transport.Requests.Count);
            Assert.Empty(second.SteamFriends);

            // The 60 seconds count from the newest answer.
            move(59);
            Assert.Same(second, await service.GetSteamFriendsAsync());
            Assert.Equal(2, transport.Requests.Count);
        }

        [Fact]
        public async Task ForceAsksGameFuseWithin60Seconds()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            await service.GetSteamFriendsAsync();
            move(1);
            SteamFriendsResponse forced = await service.GetSteamFriendsAsync(force: true);

            Assert.Equal(2, transport.Requests.Count);
            Assert.Empty(forced.SteamFriends);

            // The forced answer is the one kept from then on.
            move(30);
            Assert.Same(forced, await service.GetSteamFriendsAsync());
            Assert.Equal(2, transport.Requests.Count);
        }

        [Fact]
        public async Task AnAnswerThatSaysWhyThereIsNoListIsKeptToo()
        {
            var transport = new FakeTransport().SignedInWith("tok123")
                .Answers(200, "{\"steam_friends\":[],\"steam_friends_private\":false,\"steam_friends_unavailable\":\"not_steam_player\"}");
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            await service.GetSteamFriendsAsync();
            move(10);
            SteamFriendsResponse second = await service.GetSteamFriendsAsync();

            Assert.Single(transport.Requests);
            Assert.Equal(GameFuseSteam.NotSteamPlayer, second.SteamFriendsUnavailable);
        }

        [Fact]
        public async Task AnErrorIsNotKept()
        {
            var transport = new FakeTransport().SignedInWith("tok123")
                .Answers(503, Error("Steam could not be reached", "steam_unavailable"), "30")
                .Answers(200, TwoSteamFriends);
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            await Assert.ThrowsAsync<GameFuseApiException>(() => service.GetSteamFriendsAsync());
            move(1);
            SteamFriendsResponse second = await service.GetSteamFriendsAsync();

            Assert.Equal(2, transport.Requests.Count);
            Assert.Equal(2, second.SteamFriends.Count);
        }

        [Fact]
        public async Task AnErrorLeavesTheAnswerFromBeforeInPlace()
        {
            var transport = new FakeTransport().SignedInWith("tok123")
                .Answers(200, TwoSteamFriends)
                .Answers(503, Error("Steam could not be reached", "steam_unavailable"), "30");
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            SteamFriendsResponse first = await service.GetSteamFriendsAsync();
            move(5);
            await Assert.ThrowsAsync<GameFuseApiException>(() => service.GetSteamFriendsAsync(force: true));
            move(5);

            Assert.Same(first, await service.GetSteamFriendsAsync());
            Assert.Equal(2, transport.Requests.Count);
        }

        [Fact]
        public async Task CallsMadeWhileARequestIsOnItsWayShareIt()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends);
            transport.Hold = new TaskCompletionSource<bool>();
            FriendService service = FriendsWithClock(transport, out _);

            Task<SteamFriendsResponse> first = service.GetSteamFriendsAsync();
            Task<SteamFriendsResponse> second = service.GetSteamFriendsAsync();
            Task<SteamFriendsResponse> forced = service.GetSteamFriendsAsync(force: true);
            Assert.False(first.IsCompleted);
            Assert.Single(transport.Requests);

            transport.Hold.SetResult(true);
            SteamFriendsResponse answer = await first;

            Assert.Same(answer, await second);
            Assert.Same(answer, await forced);
            Assert.Single(transport.Requests);
            // And it is kept.
            Assert.Same(answer, await service.GetSteamFriendsAsync());
            Assert.Single(transport.Requests);
        }

        [Fact]
        public async Task AFailedSharedRequestFailsForEveryCallerAndTheNextCallAsksAgain()
        {
            var transport = new FakeTransport().SignedInWith("tok123")
                .Answers(503, Error("Steam could not be reached", "steam_unavailable"))
                .Answers(200, TwoSteamFriends);
            transport.Hold = new TaskCompletionSource<bool>();
            FriendService service = FriendsWithClock(transport, out _);

            Task<SteamFriendsResponse> first = service.GetSteamFriendsAsync();
            Task<SteamFriendsResponse> second = service.GetSteamFriendsAsync();
            transport.Hold.SetResult(true);

            await Assert.ThrowsAsync<GameFuseApiException>(() => first);
            await Assert.ThrowsAsync<GameFuseApiException>(() => second);
            Assert.Single(transport.Requests);

            Assert.Equal(2, (await service.GetSteamFriendsAsync()).SteamFriends.Count);
            Assert.Equal(2, transport.Requests.Count);
        }

        [Fact]
        public async Task OneCallerWhoStopsWaitingDoesNotStopTheOthers()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends);
            transport.Hold = new TaskCompletionSource<bool>();
            FriendService service = FriendsWithClock(transport, out _);
            var stop = new CancellationTokenSource();

            Task<SteamFriendsResponse> impatient = service.GetSteamFriendsAsync(false, stop.Token);
            Task<SteamFriendsResponse> patient = service.GetSteamFriendsAsync();
            stop.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
            Assert.False(patient.IsCompleted);

            transport.Hold.SetResult(true);
            Assert.Equal(2, (await patient).SteamFriends.Count);
            Assert.Single(transport.Requests);
        }

        [Fact]
        public async Task ACallWithACancelledTokenAsksNothing()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends);
            FriendService service = FriendsWithClock(transport, out _);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetSteamFriendsAsync(false, new CancellationToken(true)));
            Assert.Empty(transport.Requests);
        }

        [Fact]
        public async Task EmptyingTheCacheMakesTheNextCallAsk()
        {
            // GameFuseUser does this on sign-out, on a new sign-in and after LinkSteamAsync.
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);
            FriendService service = FriendsWithClock(transport, out Action<double> move);

            await service.GetSteamFriendsAsync();
            move(1);
            service.ClearSteamFriendsCache();
            SteamFriendsResponse second = await service.GetSteamFriendsAsync();

            Assert.Equal(2, transport.Requests.Count);
            Assert.Empty(second.SteamFriends);
        }

        [Fact]
        public async Task AnAnswerThatComesAfterTheCacheWasEmptiedIsNotKept()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);
            transport.Hold = new TaskCompletionSource<bool>();
            FriendService service = FriendsWithClock(transport, out _);

            Task<SteamFriendsResponse> onItsWay = service.GetSteamFriendsAsync();
            service.ClearSteamFriendsCache();
            transport.Hold.SetResult(true);
            Assert.Equal(2, (await onItsWay).SteamFriends.Count); // the caller still gets its answer

            transport.Hold = null;
            SteamFriendsResponse next = await service.GetSteamFriendsAsync();
            Assert.Equal(2, transport.Requests.Count);
            Assert.Empty(next.SteamFriends);
        }

        [Fact]
        public async Task EachPlayersServiceKeepsItsOwnAnswer()
        {
            // A new sign-in makes a new GameFuseUser with its own FriendService: nothing of the player before is given.
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, TwoSteamFriends).Answers(200, NoSteamFriends);

            SteamFriendsResponse first = await new FriendService(transport).GetSteamFriendsAsync();
            SteamFriendsResponse second = await new FriendService(transport).GetSteamFriendsAsync();

            Assert.Equal(2, transport.Requests.Count);
            Assert.Equal(2, first.SteamFriends.Count);
            Assert.Empty(second.SteamFriends);
        }
        #endregion

        #region a transport that knows no options
        /// <summary>Only an ITransport: the calls that ask for one send still work on it.</summary>
        private class PlainTransport : ITransport
        {
            public readonly List<string> Calls = new List<string>();
            public string Answer;

            public Task<TResponse> GetAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
            {
                Calls.Add("GET " + path);
                return Task.FromResult(GameFuseJson.Read<TResponse>(Answer));
            }

            public Task<TResponse> PostAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
            {
                Calls.Add("POST " + path);
                return Task.FromResult(GameFuseJson.Read<TResponse>(Answer));
            }

            public Task PostAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task<TResponse> PutAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task PutAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task<TResponse> DeleteAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task<TResponse> DeleteAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task<TResponse> PatchAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task PatchAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public Task DeleteAsync(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default) { throw new NotImplementedException(); }
            public void SetAuthHeaderProvider(Func<Dictionary<string, string>> authHeaderProvider) { }
        }

        [Fact]
        public async Task ATransportThatKnowsNoOptionsStillMakesTheCalls()
        {
            var transport = new PlainTransport { Answer = TwoSteamFriends };
            Assert.Equal(2, (await new FriendService(transport).GetSteamFriendsAsync()).SteamFriends.Count);

            transport.Answer = LinkedUserAnswer;
            Assert.Equal("Eli", (await new AuthService(transport).LinkSteamAsync("14ab")).SteamName);

            Assert.Equal(new[] { "GET steam_friends", "POST users/steam/link" }, transport.Calls);
        }
        #endregion

        #region the transport itself
        [Fact]
        public async Task TheHeadersOfACallComeAfterTheSignInHeader()
        {
            var transport = new FakeTransport().SignedInWith("tok123").Answers(200, NoSteamFriends);

            await transport.GetAsync<SteamFriendsResponse>("steam_friends", new Dictionary<string, string> { ["x-extra"] = "1" });

            Sent sent = Assert.Single(transport.Requests);
            Assert.Equal("tok123", sent.Headers["authentication-token"]);
            Assert.Equal("1", sent.Headers["x-extra"]);
        }

        [Fact]
        public async Task NoRetryIsForOneRequestOnly()
        {
            var transport = new FakeTransport(maxRetryAttempts: 2).Answers(503, "Down");

            await Assert.ThrowsAsync<GameFuseApiException>(
                () => transport.SendAsync<SteamFriendsResponse>("GET", "steam_friends", null, new ApiRequestOptions { NoRetry = true }));
            Assert.Single(transport.Requests);

            await Assert.ThrowsAsync<GameFuseApiException>(() => transport.SendAsync<SteamFriendsResponse>("GET", "steam_friends", null, null));
            Assert.Equal(1 + 3, transport.Requests.Count);
        }

        [Fact]
        public async Task ACallWithNoAnswerBodyStillFinishes()
        {
            var transport = new FakeTransport().Answers(204, "");

            await transport.PostAsync("password/reset", new { token = "t" });
            await transport.DeleteAsync("friendships/3");

            Assert.Equal(new[] { "POST", "DELETE" }, new[] { transport.Requests[0].Method, transport.Requests[1].Method });
            Assert.Equal("t", (string)transport.Requests[0].Body["token"]);
            Assert.Null(transport.Requests[1].Json);
        }
        #endregion
    }
}
