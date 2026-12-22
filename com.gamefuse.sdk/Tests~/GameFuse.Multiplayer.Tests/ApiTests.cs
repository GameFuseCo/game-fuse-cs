using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GameFuse.Exceptions;
using GameFuse.Models.Shared;
using GameFuse.Transport;
using Newtonsoft.Json;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>The plain C# part of the API calls: reading answers into the models
    /// (Runtime/Models/Shared), the error text of a failed call, and when a request is sent again
    /// (Runtime/Transport/ApiRequestRunner.cs). UnityWebRequest is not run here.</summary>
    public class ApiTests
    {
        #region a fake server
        /// <summary>Gives the answers in order (the last one again when they run out) and counts the sends.</summary>
        private class FakeServer
        {
            private readonly Queue<ApiRawResponse> answers = new Queue<ApiRawResponse>();
            private ApiRawResponse last;
            public int Sends;
            public readonly List<int> Waits = new List<int>();

            public FakeServer Answers(long status, string body)
            {
                answers.Enqueue(new ApiRawResponse { StatusCode = status, Body = body });
                return this;
            }

            public FakeServer NoAnswer(string error, bool neverSent = false)
            {
                answers.Enqueue(new ApiRawResponse { NoResponse = true, NeverSent = neverSent, Error = error });
                return this;
            }

            public Task<ApiRawResponse> SendOnce()
            {
                Sends++;
                if (answers.Count > 0) last = answers.Dequeue();
                return Task.FromResult(last);
            }

            public Task Wait(int retry)
            {
                Waits.Add(retry);
                return Task.CompletedTask;
            }

            public Task<T> Run<T>(string method, int maxRetries = 3)
            {
                return ApiRequestRunner.RunAsync<T>(method, SendOnce, Wait, maxRetries);
            }
        }

        private const string RoundWithNoPlace =
            "{\"id\":77,\"game_user_id\":5,\"game_id\":9402,\"start_time\":\"2026-12-22T10:00:00.000Z\",\"end_time\":\"2026-12-22T10:00:13.000Z\"," +
            "\"score\":46931.0,\"place\":null,\"game_type\":\"solo\",\"multiplayer_game_round_id\":null,\"metadata\":{\"time_ms\":13069,\"client\":\"unity\"}," +
            "\"created_at\":\"2026-12-22T10:00:13.100Z\",\"updated_at\":\"2026-12-22T10:00:13.100Z\"}";
        #endregion

        #region a game round with no place (fix 1)
        [Fact]
        public void ARoundWithNoPlaceReadsAsPlaceZero()
        {
            GameRound round = GameFuseJson.Read<GameRound>(RoundWithNoPlace);

            Assert.Equal(77, round.Id);
            Assert.Equal(0, round.Place);
            Assert.Equal(46931.0, round.Score);
            Assert.Equal("solo", round.GameType);
            Assert.Null(round.MultiplayerGameRoundId);
            Assert.Equal(13069L, round.Metadata["time_ms"]);
            Assert.Equal("unity", round.Metadata["client"]);
            Assert.Equal(GameRoundType.SinglePlayer, round.RoundType);
        }

        [Fact]
        public void ARoundWithNoPlaceAlsoReadsWithPlainNewtonsoft()
        {
            // A game that reads the JSON itself, with no settings, gets the same.
            GameRound round = JsonConvert.DeserializeObject<GameRound>(RoundWithNoPlace);
            Assert.Equal(0, round.Place);
        }

        [Fact]
        public void OneRoundWithNoPlaceDoesNotBreakTheList()
        {
            string json = "{\"game_rounds\":[" + RoundWithNoPlace + "," + RoundWithNoPlace.Replace("\"place\":null", "\"place\":2").Replace("\"id\":77", "\"id\":78") + "]}";

            GameRoundListResponse list = GameFuseJson.Read<GameRoundListResponse>(json);

            Assert.Equal(2, list.GameRounds.Count);
            Assert.Equal(0, list.GameRounds[0].Place);
            Assert.Equal(2, list.GameRounds[1].Place);
        }

        [Fact]
        public void ARoundWithNothingFilledInReads()
        {
            GameRound round = GameFuseJson.Read<GameRound>(
                "{\"id\":1,\"game_user_id\":5,\"start_time\":null,\"end_time\":null,\"score\":null,\"place\":null,\"game_type\":\"solo\",\"metadata\":null,\"rankings\":null}");

            Assert.Equal(0, round.Place);
            Assert.Equal(0.0, round.Score);
            Assert.Null(round.StartTime);
            Assert.NotNull(round.Metadata);
            Assert.Empty(round.Metadata);
            Assert.NotNull(round.Rankings);
            Assert.Empty(round.Rankings);
        }

        [Fact]
        public void ARankingWithNoPlaceReads()
        {
            GameRound round = GameFuseJson.Read<GameRound>(
                "{\"id\":1,\"place\":1,\"multiplayer_game_round_id\":9,\"rankings\":[" +
                "{\"id\":1,\"place\":1,\"score\":10.0,\"user\":{\"id\":5,\"username\":\"a\",\"credits\":null,\"score\":null}}," +
                "{\"id\":2,\"place\":null,\"score\":null,\"start_time\":null,\"end_time\":null,\"user\":{\"id\":6,\"username\":\"b\"}}]}");

            Assert.Equal(2, round.Rankings.Count);
            Assert.Equal(1, round.Rankings[0].Place);
            Assert.Equal(0, round.Rankings[0].User.Credits);
            Assert.Equal(0, round.Rankings[1].Place);
            Assert.Equal(0.0, round.Rankings[1].Score);
            Assert.Equal("b", round.Rankings[1].User.Username);
            Assert.Equal(GameRoundType.Multiplayer, round.RoundType);
        }

        [Fact]
        public void RoundExtraDataSavedAsTextReads()
        {
            GameRound round = GameFuseJson.Read<GameRound>("{\"id\":1,\"metadata\":\"{\\\"time_ms\\\":13069}\"}");
            Assert.Equal(13069L, round.Metadata["time_ms"]);

            GameRound odd = GameFuseJson.Read<GameRound>("{\"id\":2,\"metadata\":\"just text\"}");
            Assert.Empty(odd.Metadata);
        }

        [Fact]
        public void NullNumbersInOtherModelsReadAsZero()
        {
            User user = GameFuseJson.Read<User>("{\"id\":5,\"username\":\"dunejs\",\"credits\":null,\"score\":null,\"number_of_logins\":null,\"events_total\":null}");
            Assert.Equal(5, user.Id);
            Assert.Equal(0, user.Credits);
            Assert.Equal(0, user.Score);
            Assert.Equal(0, user.NumberOfLogins);

            Group group = GameFuseJson.Read<Group>("{\"id\":3,\"name\":\"Crew\",\"can_auto_join\":null,\"is_invite_only\":null,\"max_group_size\":null,\"searchable\":null,\"member_count\":2,\"members\":null}");
            Assert.False(group.CanAutoJoin);
            Assert.Equal(0, group.MaxGroupSize);
            Assert.Equal(2, group.MemberCount);
            Assert.NotNull(group.Members);

            StoreItem item = GameFuseJson.Read<StoreItem>("{\"id\":4,\"name\":\"Sled\",\"cost\":null}");
            Assert.Equal(0, item.Cost);

            Message message = GameFuseJson.Read<Message>("{\"id\":8,\"text\":\"gg\",\"user_id\":5,\"read\":null,\"read_by\":null}");
            Assert.False(message.Read);
            Assert.NotNull(message.ReadBy);

            GroupAttributeResponseItem attribute = GameFuseJson.Read<GroupAttributeResponseItem>("{\"id\":1,\"key\":\"k\",\"value\":\"v\",\"creator_id\":null,\"can_edit\":null}");
            Assert.Equal(0, attribute.CreatorId);
            Assert.False(attribute.CanEdit);
        }
        #endregion

        #region when a request is sent again (fix 2)
        [Fact]
        public async Task APostWhoseAnswerCannotBeReadIsSentOnce()
        {
            // The server saved the round (201); only reading the answer fails.
            var server = new FakeServer().Answers(201, "{\"id\":77,\"place\":\"not a number\"}");

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>("POST"));

            Assert.Equal(1, server.Sends);
            Assert.Empty(server.Waits);
            Assert.Equal(HttpStatusCode.Created, error.StatusCode);
            Assert.Equal("{\"id\":77,\"place\":\"not a number\"}", error.ResponseBody);
            Assert.Contains("could not be read", error.Message);
            Assert.NotNull(error.InnerException);
        }

        [Fact]
        public async Task APostOfARoundWithNoPlaceIsSentOnceAndReads()
        {
            var server = new FakeServer().Answers(201, RoundWithNoPlace);

            GameRound round = await server.Run<GameRound>("POST");

            Assert.Equal(1, server.Sends);
            Assert.Equal(0, round.Place);
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task AnAnswerThatCannotBeReadIsNeverSentAgain(string method)
        {
            var server = new FakeServer().Answers(200, "this is not JSON");

            await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>(method));

            Assert.Equal(1, server.Sends);
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task AChangeIsNotSentAgainAfterAServerError(string method)
        {
            var server = new FakeServer().Answers(500, "{\"status\":500,\"error\":\"Internal Server Error\"}");

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>(method));

            Assert.Equal(1, server.Sends);
            Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
            Assert.Equal("Internal Server Error", error.Message);
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task AChangeIsNotSentAgainWhenNoAnswerCameBack(string method)
        {
            // A timeout: the server may already have done the work.
            var server = new FakeServer().NoAnswer("Request timeout");

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>(method));

            Assert.Equal(1, server.Sends);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
            Assert.Equal("Network error: Request timeout", error.Message);
        }

        [Fact]
        public async Task AChangeIsSentAgainWhenItNeverLeft()
        {
            var server = new FakeServer()
                .NoAnswer("Cannot connect to destination host", neverSent: true)
                .NoAnswer("Cannot connect to destination host", neverSent: true)
                .Answers(201, RoundWithNoPlace);

            GameRound round = await server.Run<GameRound>("POST");

            Assert.Equal(3, server.Sends);
            Assert.Equal(new[] { 1, 2 }, server.Waits);
            Assert.Equal(77, round.Id);
        }

        [Fact]
        public async Task AChangeThatNeverLeavesGivesUpAfterTheRetries()
        {
            var server = new FakeServer().NoAnswer("Cannot resolve destination host", neverSent: true);

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>("POST", maxRetries: 2));

            Assert.Equal(3, server.Sends);
            Assert.Equal("Network error: Cannot resolve destination host", error.Message);
        }

        [Fact]
        public async Task AGetIsSentAgainAfterAServerError()
        {
            var server = new FakeServer().Answers(503, "").Answers(502, "<html>Bad Gateway</html>").Answers(200, RoundWithNoPlace);

            GameRound round = await server.Run<GameRound>("GET");

            Assert.Equal(3, server.Sends);
            Assert.Equal(new[] { 1, 2 }, server.Waits);
            Assert.Equal(77, round.Id);
        }

        [Fact]
        public async Task AGetIsSentAgainWhenNoAnswerCameBack()
        {
            var server = new FakeServer().NoAnswer("Request timeout").Answers(200, RoundWithNoPlace);

            GameRound round = await server.Run<GameRound>("GET");

            Assert.Equal(2, server.Sends);
            Assert.Equal(77, round.Id);
        }

        [Fact]
        public async Task AGetGivesUpAfterTheRetries()
        {
            var server = new FakeServer().Answers(500, "");

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>("GET"));

            Assert.Equal(4, server.Sends); // the first try and 3 more
            Assert.Equal(new[] { 1, 2, 3 }, server.Waits);
            Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        }

        [Theory]
        [InlineData("GET")]
        [InlineData("POST")]
        public async Task ARefusedRequestIsNotSentAgain(string method)
        {
            var server = new FakeServer().Answers(422, "The user with duneunreal does not exist for this game");

            await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<GameRound>(method));

            Assert.Equal(1, server.Sends);
        }

        [Fact]
        public async Task ARequestThatCannotBeBuiltIsNotSentAgain()
        {
            int tries = 0;
            Func<Task<ApiRawResponse>> broken = () => { tries++; throw new InvalidOperationException("no body"); };

            var error = await Assert.ThrowsAsync<GameFuseApiException>(
                () => ApiRequestRunner.RunAsync<GameRound>("POST", broken, _ => Task.CompletedTask, 3));

            Assert.Equal(1, tries);
            Assert.Contains("no body", error.Message);
        }

        [Fact]
        public async Task ACancelledRequestIsNotSent()
        {
            var server = new FakeServer().Answers(200, RoundWithNoPlace);
            var cancelled = new CancellationToken(true);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => ApiRequestRunner.RunAsync<GameRound>("GET", server.SendOnce, server.Wait, 3, null, cancelled));

            Assert.Equal(0, server.Sends);
        }

        [Fact]
        public async Task AnEmptyAnswerGivesNull()
        {
            var server = new FakeServer().Answers(204, "");
            Assert.Null(await server.Run<GameRound>("DELETE"));
            Assert.Equal(1, server.Sends);
        }

        [Fact]
        public void OnlyAFailedConnectionIsCertainNeverToHaveLeft()
        {
            Assert.True(ApiRequestRunner.IsCertainNothingWasSent("Cannot connect to destination host"));
            Assert.True(ApiRequestRunner.IsCertainNothingWasSent("Cannot resolve destination host"));
            Assert.False(ApiRequestRunner.IsCertainNothingWasSent("Request timeout"));
            Assert.False(ApiRequestRunner.IsCertainNothingWasSent("Request aborted"));
            Assert.False(ApiRequestRunner.IsCertainNothingWasSent("Unknown Error"));
            Assert.False(ApiRequestRunner.IsCertainNothingWasSent(null));
        }
        #endregion

        #region the server's error text (fix 3)
        [Fact]
        public async Task AFailedCallCarriesTheServersPlainText()
        {
            var server = new FakeServer().Answers(422, "The user with duneunreal does not exist for this game");

            var error = await Assert.ThrowsAsync<GameFuseApiException>(() => server.Run<User>("POST"));

            Assert.Equal("The user with duneunreal does not exist for this game", error.Message);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, error.StatusCode);
            Assert.Equal("The user with duneunreal does not exist for this game", error.ResponseBody);
        }

        [Fact]
        public async Task AWrongPasswordCarriesTheServersText()
        {
            var server = new FakeServer().Answers(401, "Invalid email or password");

            var error = await Assert.ThrowsAsync<GameFuseNotAuthenticatedException>(() => server.Run<User>("POST"));

            Assert.Equal("Invalid email or password", error.Message);
            Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
            Assert.Equal("Invalid email or password", error.ResponseBody);
        }

        [Theory]
        [InlineData("{\"error\":\"Multiplayer is not switched on for this game\"}", "Multiplayer is not switched on for this game")]
        [InlineData("{\"message\":\"Leaderboard not found\"}", "Leaderboard not found")]
        [InlineData("{\"message\":\"Could not save\",\"details\":\"name is too long\"}", "Could not save: name is too long")]
        [InlineData("{\"errors\":[\"Email is taken\",\"Username is taken\"]}", "Email is taken; Username is taken")]
        [InlineData("{\"errors\":{\"email\":[\"is taken\"]}}", "email is taken")]
        [InlineData("{\"error\":\"  spaced  \"}", "spaced")]
        [InlineData("\"A JSON string\"", "A JSON string")]
        [InlineData("  Only group admins can invite others!\n", "Only group admins can invite others!")]
        [InlineData("{ this is not really JSON", "{ this is not really JSON")]
        public void TheErrorTextIsReadFromTextOrJson(string body, string expected)
        {
            GameFuseApiException error = ApiErrorReader.ToException(HttpStatusCode.UnprocessableEntity, body);

            Assert.Equal(expected, error.Message);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, error.StatusCode);
            Assert.Equal(body, error.ResponseBody);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("<!DOCTYPE html><html><body>We're sorry, but something went wrong.</body></html>")]
        [InlineData("{}")]
        [InlineData("{\"error\":null}")]
        public void WithNoErrorTextTheMessageNamesTheStatus(string body)
        {
            GameFuseApiException error = ApiErrorReader.ToException(HttpStatusCode.UnprocessableEntity, body);

            Assert.Equal("Request failed with status: UnprocessableEntity", error.Message);
            Assert.Equal(body, error.ResponseBody);
        }

        [Fact]
        public void TheKindOfExceptionFollowsTheStatus()
        {
            Assert.IsType<GameFuseNotAuthenticatedException>(ApiErrorReader.ToException(HttpStatusCode.Unauthorized, "Failed to verify game"));
            Assert.Equal("Failed to verify game", ApiErrorReader.ToException(HttpStatusCode.Unauthorized, "Failed to verify game").Message);
            Assert.Equal("User is not authenticated. Please sign in first.", ApiErrorReader.ToException(HttpStatusCode.Unauthorized, "").Message);

            var forbidden = ApiErrorReader.ToException(HttpStatusCode.Forbidden, "{\"error\":\"Multiplayer is not switched on for this game\"}");
            Assert.IsType<GameFuseForbiddenException>(forbidden);
            Assert.Equal("Multiplayer is not switched on for this game", forbidden.Message);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            var notFound = ApiErrorReader.ToException(HttpStatusCode.NotFound, "Attribute not found!");
            Assert.IsType<GameFuseNotFoundException>(notFound);
            Assert.Equal("Attribute not found!", notFound.Message);

            var withCode = ApiErrorReader.ToException(HttpStatusCode.BadRequest, "{\"message\":\"No\",\"code\":\"E42\"}");
            Assert.Equal("E42", withCode.ApiErrorCode);
            Assert.Equal("No", withCode.Message);
        }

        [Fact]
        public void AVeryLongErrorTextIsCut()
        {
            GameFuseApiException error = ApiErrorReader.ToException(HttpStatusCode.BadRequest, new string('x', 5000));
            Assert.Equal(1000, error.Message.Length);
            Assert.Equal(5000, error.ResponseBody.Length);
        }
        #endregion

        #region leaderboard extra data (fix 5)
        private static LeaderboardEntryModel Entry(string metadataJson)
        {
            string json = "{\"leaderboard_entries\":[{\"username\":\"dunejs\",\"score\":46931.0,\"leaderboard_name\":\"dune-dash-solo\",\"game_user_id\":5,\"metadata\":" + metadataJson + ",\"created_at\":\"2026-12-22 10:00:13\"}]}";
            return GameFuseJson.Read<LeaderboardEntriesResponse>(json).LeaderboardEntries[0];
        }

        [Fact]
        public void ExtraDataSentAsAnObjectReads()
        {
            LeaderboardEntryModel entry = Entry("{\"time_ms\":13069,\"hits\":0,\"client\":\"unity\"}");

            Assert.Equal(13069L, entry.MetadataDictionary["time_ms"]);
            Assert.Equal(0L, entry.MetadataDictionary["hits"]);
            Assert.Equal("unity", entry.MetadataDictionary["client"]);
            Assert.Equal(3, entry.MetadataDictionary.Count);
        }

        [Fact]
        public void ExtraDataSentAsTextReads()
        {
            // How this package's entries come back: the object as JSON text.
            LeaderboardEntryModel entry = Entry("\"{\\\"time_ms\\\":13084,\\\"hits\\\":1,\\\"client\\\":\\\"unity\\\"}\"");

            Assert.IsType<string>(entry.Metadata); // Metadata itself is unchanged
            Assert.Equal("{\"time_ms\":13084,\"hits\":1,\"client\":\"unity\"}", entry.Metadata);
            Assert.Equal(13084L, entry.MetadataDictionary["time_ms"]);
            Assert.Equal("unity", entry.MetadataDictionary["client"]);
        }

        [Fact]
        public void ExtraDataWrappedAsTextTwiceReads()
        {
            // How old entries saved by the JavaScript library come back: "\"{\\\"time_ms\\\":13069}\""
            LeaderboardEntryModel entry = Entry("\"\\\"{\\\\\\\"time_ms\\\\\\\":13069}\\\"\"");

            Assert.Equal("\"{\\\"time_ms\\\":13069}\"", entry.Metadata);
            Assert.Equal(13069L, entry.MetadataDictionary["time_ms"]);
            Assert.Single(entry.MetadataDictionary);
        }

        [Fact]
        public void ExtraDataKeepsItsKindsOfValue()
        {
            LeaderboardEntryModel entry = Entry("\"{\\\"time_ms\\\":\\\"13084\\\",\\\"ratio\\\":0.5,\\\"won\\\":true,\\\"none\\\":null,\\\"when\\\":\\\"2026-12-22T10:00:00Z\\\",\\\"laps\\\":[1,2.5,\\\"x\\\"],\\\"car\\\":{\\\"color\\\":\\\"red\\\"}}\"");
            IReadOnlyDictionary<string, object> data = entry.MetadataDictionary;

            Assert.Equal("13084", data["time_ms"]); // Unreal saves numbers as text
            Assert.Equal(0.5, data["ratio"]);
            Assert.Equal(true, data["won"]);
            Assert.Null(data["none"]);
            Assert.Equal("2026-12-22T10:00:00Z", data["when"]); // text stays text
            Assert.Equal(new List<object> { 1L, 2.5, "x" }, (List<object>)data["laps"]);
            Assert.Equal("red", ((Dictionary<string, object>)data["car"])["color"]);
        }

        [Theory]
        [InlineData("null")]
        [InlineData("\"\"")]
        [InlineData("\"   \"")]
        [InlineData("\"not json\"")]
        [InlineData("\"{broken\"")]
        [InlineData("42")]
        [InlineData("[1,2]")]
        [InlineData("\"[1,2]\"")]
        [InlineData("{}")]
        [InlineData("\"{}\"")]
        public void ExtraDataThatIsNotAnObjectIsEmpty(string metadataJson)
        {
            LeaderboardEntryModel entry = Entry(metadataJson);

            Assert.NotNull(entry.MetadataDictionary);
            Assert.Empty(entry.MetadataDictionary);
        }

        [Fact]
        public void AnEntryWithNoExtraDataAtAllIsEmpty()
        {
            var entry = GameFuseJson.Read<LeaderboardEntryModel>("{\"username\":\"a\",\"score\":1}");
            Assert.Null(entry.Metadata);
            Assert.Empty(entry.MetadataDictionary);

            var old = GameFuseJson.Read<LeaderboardEntry>("{\"username\":\"a\",\"score\":1,\"rank\":null,\"custom_data\":\"{\\\"a\\\":1}\"}");
            Assert.Equal(0, old.Rank);
            Assert.Equal(1L, old.CustomDataDictionary["a"]);
        }
        #endregion

        #region chats and the game (fixes 4 and 7)
        [Fact]
        public void AGroupsChatKnowsItsGroup()
        {
            // The server sends no group_id; the group is the chat's creator.
            var chats = GameFuseJson.Read<PaginatedChatsResponse>(
                "{\"direct_chats\":[{\"id\":1,\"creator_id\":5,\"creator_type\":\"User\",\"messages\":[],\"participants\":[]}]," +
                "\"group_chats\":[{\"id\":2,\"creator_id\":31,\"creator_type\":\"Group\",\"messages\":[],\"participants\":[]}," +
                "{\"id\":3,\"creator_id\":31,\"creator_type\":\"Group\",\"group_id\":44}]}");

            Assert.Null(chats.DirectChats[0].GroupId);
            Assert.Equal(31, chats.GroupChats[0].GroupId);
            Assert.Equal(44, chats.GroupChats[1].GroupId); // the server's group_id wins when it is sent
        }

        [Fact]
        public void TheGameReadsWithItsVariables()
        {
            var game = GameFuseJson.Read<GameFuseGameInfo>(
                "{\"id\":9402,\"name\":\"Test Game\",\"token\":\"t\",\"description\":\"for my testing\"," +
                "\"game_variables\":[{\"id\":1,\"key\":\"track\",\"value\":\"dunes\"},{\"id\":2,\"key\":\"laps\",\"value\":\"3\"}]," +
                "\"files_url\":\"https://hosting.gamefuse.co/_gamefuse/files/9402\",\"files_key\":\"gfk_x\"}");

            Assert.Equal(9402, game.Id);
            Assert.Equal("Test Game", game.Name);
            Assert.Equal("for my testing", game.Description);
            Assert.Equal(2, game.Variables.Count);
            Assert.Equal("dunes", game.Variables["track"]);
            Assert.Equal("3", game.Variables["laps"]);
            Assert.Equal("track", game.GameVariables[0].Key);

            var none = GameFuseJson.Read<GameFuseGameInfo>("{\"id\":9402,\"name\":\"Test Game\",\"description\":null,\"game_variables\":[]}");
            Assert.Empty(none.Variables);
            Assert.Null(none.Description);
        }
        #endregion
    }
}
