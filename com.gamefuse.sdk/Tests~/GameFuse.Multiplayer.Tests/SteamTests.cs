using System;
using System.Net;
using GameFuse.Exceptions;
using GameFuse.Models.Auth;
using GameFuse.Models.Shared;
using GameFuse.Transport;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GameFuse.Tests
{
    /// <summary>Sign in with Steam, the plain C# part: the ticket helper, the request that is sent,
    /// and reading the answers of POST /api/v3/users/steam and GET /api/v3/steam_friends.
    /// UnityWebRequest is not run here. The calls themselves (path, body, headers, error codes, no second
    /// send, the 60 second cache) are in SteamServiceTests.cs.</summary>
    public class SteamTests
    {
        private const string SteamSignInAnswer =
            "{\"id\":5,\"username\":\"gabe\",\"credits\":120,\"score\":7,\"email\":\"\",\"is_new_user\":true," +
            "\"last_login\":\"2026-12-28T10:00:00.000Z\",\"number_of_logins\":1,\"authentication_token\":\"tok123\"," +
            "\"steam_id\":\"76561197960287930\",\"steam_name\":\"Gabe\",\"steam_avatar_url\":\"https://avatars.example.com/gabe_full.jpg\"}";

        #region the ticket helper
        [Fact]
        public void TicketBytesBecomeLowercaseHex()
        {
            Assert.Equal("00010a0fff80", GameFuseSteam.TicketToHex(new byte[] { 0x00, 0x01, 0x0A, 0x0F, 0xFF, 0x80 }, 6));
        }

        [Fact]
        public void OnlyTheGivenLengthIsUsed()
        {
            // Steamworks.NET gives a 2560 byte array and says how many bytes are the ticket.
            var ticket = new byte[2560];
            ticket[0] = 0x14;
            ticket[1] = 0xAB;
            ticket[2] = 0xCD;

            Assert.Equal("14ab", GameFuseSteam.TicketToHex(ticket, 2));
            Assert.Equal("", GameFuseSteam.TicketToHex(ticket, 0));
        }

        [Fact]
        public void AWholeArrayBecomesHex()
        {
            Assert.Equal("deadbeef", GameFuseSteam.TicketToHex(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }));
            Assert.Equal("", GameFuseSteam.TicketToHex(new byte[0]));
        }

        [Fact]
        public void EveryByteValueGivesTwoHexCharacters()
        {
            var ticket = new byte[256];
            for (int i = 0; i < 256; i++) ticket[i] = (byte)i;

            string hex = GameFuseSteam.TicketToHex(ticket, 256);

            Assert.Equal(512, hex.Length);
            Assert.Equal(BitConverter.ToString(ticket).Replace("-", "").ToLowerInvariant(), hex);
        }

        [Fact]
        public void AWrongTicketOrLengthIsRefused()
        {
            Assert.Throws<ArgumentNullException>(() => GameFuseSteam.TicketToHex(null, 0));
            Assert.Throws<ArgumentNullException>(() => GameFuseSteam.TicketToHex(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => GameFuseSteam.TicketToHex(new byte[4], 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => GameFuseSteam.TicketToHex(new byte[4], -1));
        }

        [Fact]
        public void TheDefaultIdentityIsGamefuse()
        {
            Assert.Equal("gamefuse", GameFuseSteam.DefaultIdentity);
        }
        #endregion

        #region the request
        [Fact]
        public void TheSignInRequestHasTheNamesTheServerReads()
        {
            // UnityWebRequestTransport sends JsonConvert.SerializeObject(body).
            JObject sent = JObject.Parse(JsonConvert.SerializeObject(new SteamSignInRequest
            {
                Ticket = "14ab",
                Identity = "mygame",
                GameId = "9402",
                GameToken = "key",
            }));

            Assert.Equal("14ab", (string)sent["ticket"]);
            Assert.Equal("mygame", (string)sent["identity"]);
            Assert.Equal("9402", (string)sent["game_id"]);
            Assert.Equal("key", (string)sent["game_token"]);
            Assert.Equal(4, sent.Count);
        }

        [Fact]
        public void WithNoIdentityNoneIsSent()
        {
            JObject sent = JObject.Parse(JsonConvert.SerializeObject(new SteamSignInRequest { Ticket = "14ab", GameId = "9402", GameToken = "key" }));

            Assert.False(sent.ContainsKey("identity"));
            Assert.Equal(3, sent.Count);
        }
        #endregion

        #region reading the answers
        [Fact]
        public void TheSteamSignInAnswerReadsAsASignedInUser()
        {
            User user = GameFuseJson.Read<User>(SteamSignInAnswer);

            Assert.Equal(5, user.Id);
            Assert.Equal("gabe", user.Username);
            Assert.Equal(120, user.Credits);
            Assert.Equal(7, user.Score);
            Assert.Equal("", user.Email); // a player made by Steam sign-in has no email
            Assert.True(user.IsSteamUser);
            Assert.Equal(1, user.NumberOfLogins);
            Assert.Equal("tok123", user.AuthenticationToken);
            Assert.Equal("76561197960287930", user.SteamId);
            Assert.Equal("Gabe", user.SteamName);
            Assert.Equal("https://avatars.example.com/gabe_full.jpg", user.SteamAvatarUrl);
        }

        [Fact]
        public void AUserWhoDidNotSignInWithSteamHasNoSteamFields()
        {
            User user = GameFuseJson.Read<User>("{\"id\":6,\"username\":\"plain\",\"credits\":0,\"score\":0,\"authentication_token\":\"t\"}");

            Assert.Null(user.SteamId);
            Assert.Null(user.SteamName);
            Assert.Null(user.SteamAvatarUrl);
            Assert.False(user.IsSteamUser);

            User withNulls = GameFuseJson.Read<User>("{\"id\":6,\"username\":\"plain\",\"steam_id\":null,\"steam_name\":null,\"steam_avatar_url\":null}");
            Assert.Null(withNulls.SteamId);
            Assert.Null(withNulls.SteamName);
            Assert.Null(withNulls.SteamAvatarUrl);
            Assert.False(withNulls.IsSteamUser);
        }

        [Fact]
        public void IsSteamUserIsNotSentBack()
        {
            User user = GameFuseJson.Read<User>(SteamSignInAnswer);
            Assert.DoesNotContain("IsSteamUser", JsonConvert.SerializeObject(user));
        }

        [Fact]
        public void ASteamIdSentAsANumberKeepsEveryDigit()
        {
            // The server sends text; a 64-bit number would still read whole.
            User user = GameFuseJson.Read<User>("{\"id\":5,\"steam_id\":76561197960287930}");
            Assert.Equal("76561197960287930", user.SteamId);
        }

        [Fact]
        public void SteamFriendsRead()
        {
            SteamFriendsResponse answer = GameFuseJson.Read<SteamFriendsResponse>(
                "{\"steam_friends\":[" +
                "{\"id\":8,\"username\":\"alyx\",\"credits\":3,\"score\":40,\"email\":\"8_a@example.com\",\"is_new_user\":false," +
                "\"steam_id\":\"76561197960265731\",\"steam_name\":\"Alyx\",\"steam_avatar_url\":\"https://avatars.example.com/alyx.jpg\"}," +
                "{\"id\":9,\"username\":\"barney\",\"credits\":null,\"score\":null,\"email\":\"9_b@example.com\",\"is_new_user\":true," +
                "\"steam_id\":\"76561197960265732\",\"steam_name\":\"Barney\",\"steam_avatar_url\":null}]," +
                "\"steam_friends_private\":false}");

            Assert.False(answer.SteamFriendsPrivate);
            Assert.Null(answer.SteamFriendsUnavailable);
            Assert.Equal(2, answer.SteamFriends.Count);
            Friend alyx = answer.SteamFriends[0];
            Assert.Equal(8, alyx.Id);
            Assert.Equal("alyx", alyx.Username);
            Assert.Equal(3, alyx.Credits);
            Assert.Equal(40, alyx.Score);
            Assert.Equal("76561197960265731", alyx.SteamId);
            Assert.Equal("Alyx", alyx.SteamName);
            Assert.Equal("https://avatars.example.com/alyx.jpg", alyx.SteamAvatarUrl);
            Assert.True(alyx.IsSteamUser);
            Assert.Equal(0, answer.SteamFriends[1].Credits);
            Assert.Equal("Barney", answer.SteamFriends[1].SteamName);
            Assert.Null(answer.SteamFriends[1].SteamAvatarUrl);
        }

        [Fact]
        public void APrivateSteamFriendsListReadsAsEmptyAndPrivate()
        {
            SteamFriendsResponse answer = GameFuseJson.Read<SteamFriendsResponse>("{\"steam_friends\":[],\"steam_friends_private\":true}");

            Assert.True(answer.SteamFriendsPrivate);
            Assert.NotNull(answer.SteamFriends);
            Assert.Empty(answer.SteamFriends);
        }

        [Theory]
        [InlineData("not_steam_player")]
        [InlineData("steam_not_set_up")]
        public void WhyThereIsNoSteamFriendsListIsRead(string why)
        {
            SteamFriendsResponse answer = GameFuseJson.Read<SteamFriendsResponse>(
                "{\"steam_friends\":[],\"steam_friends_private\":false,\"steam_friends_unavailable\":\"" + why + "\"}");

            Assert.Equal(why, answer.SteamFriendsUnavailable);
            Assert.False(answer.SteamFriendsPrivate);
            Assert.Empty(answer.SteamFriends);
        }

        [Fact]
        public void TheWordsForNoSteamFriendsListAreTheOnesTheServerSends()
        {
            Assert.Equal("not_steam_player", GameFuseSteam.NotSteamPlayer);
            Assert.Equal("steam_not_set_up", GameFuseSteam.SteamNotSetUp);
        }

        [Fact]
        public void WithAListThereIsNoReasonForNone()
        {
            SteamFriendsResponse answer = GameFuseJson.Read<SteamFriendsResponse>("{\"steam_friends\":[],\"steam_friends_private\":false,\"steam_friends_unavailable\":null}");

            Assert.Null(answer.SteamFriendsUnavailable);
            Assert.Empty(answer.SteamFriends);
        }

        [Fact]
        public void OtherPlayersCarryTheSteamNameAndPictureButNoSteamId()
        {
            // The server sends steam_id only for the signed-in player and in steam_friends.
            FriendshipDataResponse data = GameFuseJson.Read<FriendshipDataResponse>(
                "{\"friends\":[{\"id\":8,\"username\":\"alyx\",\"steam_name\":\"Alyx\",\"steam_avatar_url\":\"https://avatars.example.com/alyx.jpg\"}," +
                "{\"id\":10,\"username\":\"plain\"}]," +
                "\"outgoing_friend_requests\":[{\"id\":11,\"username\":\"eli\",\"friendship_id\":3,\"steam_name\":\"Eli\"}]," +
                "\"incoming_friend_requests\":[{\"id\":12,\"username\":\"plain2\",\"friendship_id\":4}]}");

            Assert.Null(data.Friends[0].SteamId);
            Assert.Equal("Alyx", data.Friends[0].SteamName);
            Assert.Equal("https://avatars.example.com/alyx.jpg", data.Friends[0].SteamAvatarUrl);
            Assert.True(data.Friends[0].IsSteamUser);
            Assert.Null(data.Friends[1].SteamName);
            Assert.Null(data.Friends[1].SteamAvatarUrl);
            Assert.False(data.Friends[1].IsSteamUser);
            Assert.Null(data.OutgoingFriendRequests[0].SteamId);
            Assert.Equal("Eli", data.OutgoingFriendRequests[0].SteamName);
            Assert.True(data.OutgoingFriendRequests[0].IsSteamUser);
            Assert.False(data.IncomingFriendRequests[0].IsSteamUser);
        }

        [Fact]
        public void AUserOnALeaderboardIsASteamUserWhenTheSteamNameIsThere()
        {
            Assert.True(GameFuseJson.Read<UserRankInfo>("{\"id\":8,\"username\":\"alyx\",\"steam_name\":\"Alyx\"}").IsSteamUser);
            Assert.False(GameFuseJson.Read<UserRankInfo>("{\"id\":10,\"username\":\"plain\"}").IsSteamUser);
        }
        #endregion

        #region when Steam sign-in is refused
        [Theory]
        [InlineData(HttpStatusCode.UnprocessableEntity, "Steam is not set up for this game")]
        [InlineData(HttpStatusCode.ServiceUnavailable, "Steam could not be reached")]
        [InlineData((HttpStatusCode)429, "Too many tries")]
        public void TheErrorTextIsTheOneTheServerSent(HttpStatusCode status, string text)
        {
            GameFuseApiException error = ApiErrorReader.ToException(status, "{\"error\":\"" + text + "\"}");

            Assert.Equal(text, error.Message);
            Assert.Equal(status, error.StatusCode);
            Assert.Null(error.ApiErrorCode);
            Assert.Null(error.RetryAfterSeconds);
        }

        [Theory]
        [InlineData("30", 30)]
        [InlineData(" 5 ", 5)]
        [InlineData("0", 0)]
        public void TheSecondsToWaitAreRead(string header, int seconds)
        {
            Assert.Equal(seconds, ApiErrorReader.SecondsFrom(header));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("soon")]
        [InlineData("-3")]
        [InlineData("Wed, 21 Oct 2026 07:28:00 GMT")]
        public void AWaitThatIsNotANumberOfSecondsIsLeftOut(string header)
        {
            Assert.Null(ApiErrorReader.SecondsFrom(header));
        }

        [Fact]
        public void ARefusedTicketIsANotSignedInError()
        {
            GameFuseApiException error = ApiErrorReader.ToException(HttpStatusCode.Unauthorized, "{\"error\":\"Steam refused the ticket\"}");

            Assert.IsType<GameFuseNotAuthenticatedException>(error);
            Assert.Equal("Steam refused the ticket", error.Message);
        }
        #endregion
    }
}
