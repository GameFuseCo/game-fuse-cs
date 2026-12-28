using GameFuse.Transport;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace GameFuse.Models.Shared
{
    /// <summary>
    /// Represents the type of a game round.
    /// </summary>
    public enum GameRoundType
    {
        /// <summary>
        /// A single-player game round.
        /// </summary>
        SinglePlayer,
        
        /// <summary>
        /// A multiplayer game round.
        /// </summary>
        Multiplayer
    }

    /// <summary>
    /// Consolidated model that represents a game round in GameFuse.
    /// Covers both single-player and multiplayer use cases.
    /// </summary>
    public class GameRound
    {
        /// <summary>
        /// The game round's unique identifier.
        /// </summary>
        [JsonProperty("id")]
        public int Id { get; internal set; }

        /// <summary>
        /// The ID of the user who created the game round.
        /// </summary>
        [JsonProperty("game_user_id")]
        public int GameUserId { get; internal set; }

        /// <summary>
        /// The start time of the game round.
        /// </summary>
        [JsonProperty("start_time")]
        public string StartTime { get; internal set; }

        /// <summary>
        /// The end time of the game round.
        /// </summary>
        [JsonProperty("end_time")]
        public string EndTime { get; internal set; }

        /// <summary>
        /// The score achieved in the game round.
        /// </summary>
        [JsonProperty("score", NullValueHandling = NullValueHandling.Ignore)]
        public double Score { get; internal set; }

        /// <summary>
        /// The place finished in the game round. 0 means the round has no place
        /// (none was given when it was saved).
        /// </summary>
        [JsonProperty("place", NullValueHandling = NullValueHandling.Ignore)]
        public int Place { get; internal set; }

        /// <summary>
        /// The type of game played.
        /// </summary>
        [JsonProperty("game_type")]
        public string GameType { get; internal set; }

        /// <summary>
        /// The ID of the associated multiplayer game round, if applicable.
        /// </summary>
        [JsonProperty("multiplayer_game_round_id")]
        public int? MultiplayerGameRoundId { get; internal set; }

        /// <summary>
        /// Additional metadata related to the game round. Empty when the round has none.
        /// </summary>
        [JsonProperty("metadata", NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, object> Metadata { get; internal set; }

        /// <summary>
        /// Rankings of all participants in a multiplayer game round, if applicable.
        /// </summary>
        [JsonProperty("rankings", NullValueHandling = NullValueHandling.Ignore)]
        public List<RankingEntry> Rankings { get; internal set; }

        /// <summary>
        /// The date and time when the game round was created.
        /// </summary>
        [JsonProperty("created_at")]
        public string CreatedAt { get; internal set; }

        /// <summary>
        /// The date and time when the game round was last updated.
        /// </summary>
        [JsonProperty("updated_at")]
        public string UpdatedAt { get; internal set; }

        /// <summary>
        /// Gets the type of the game round.
        /// </summary>
        [JsonIgnore]
        public GameRoundType RoundType
        {
            get
            {
                return MultiplayerGameRoundId.HasValue || 
                       (Rankings != null && Rankings.Count > 0) 
                       ? GameRoundType.Multiplayer 
                       : GameRoundType.SinglePlayer;
            }
        }

        /// <summary>
        /// Creates a new GameRound instance with empty collections.
        /// </summary>
        public GameRound()
        {
            Metadata = new Dictionary<string, object>();
            Rankings = new List<RankingEntry>();
        }
    }

    /// <summary>
    /// Represents a player's ranking entry in a multiplayer game round.
    /// </summary>
    public class RankingEntry
    {
        /// <summary>
        /// The unique identifier of the game round for this ranking.
        /// </summary>
        [JsonProperty("id")]
        public int Id { get; internal set; }
        
        /// <summary>
        /// The place finished in the game round. 0 means the round has no place
        /// (none was given when it was saved).
        /// </summary>
        [JsonProperty("place", NullValueHandling = NullValueHandling.Ignore)]
        public int Place { get; internal set; }

        /// <summary>
        /// The score achieved in the game round.
        /// </summary>
        [JsonProperty("score", NullValueHandling = NullValueHandling.Ignore)]
        public double Score { get; internal set; }

        /// <summary>
        /// The start time of the game round.
        /// </summary>
        [JsonProperty("start_time")]
        public string StartTime { get; internal set; }

        /// <summary>
        /// The end time of the game round.
        /// </summary>
        [JsonProperty("end_time")]
        public string EndTime { get; internal set; }

        /// <summary>
        /// The user associated with this ranking entry.
        /// </summary>
        [JsonProperty("user")]
        public UserRankInfo User { get; internal set; }
    }

    /// <summary>
    /// Represents user information in a ranking entry.
    /// </summary>
    public class UserRankInfo
    {
        /// <summary>
        /// The user's ID.
        /// </summary>
        [JsonProperty("id")]
        public int Id { get; internal set; }

        /// <summary>
        /// The user's username.
        /// </summary>
        [JsonProperty("username")]
        public string Username { get; internal set; }

        /// <summary>
        /// The user's email.
        /// </summary>
        [JsonProperty("email")]
        public string Email { get; internal set; }

        /// <summary>
        /// The display email for the user.
        /// </summary>
        [JsonProperty("display_email", NullValueHandling = NullValueHandling.Ignore)]
        public string? DisplayEmail { get; internal set; }

        /// <summary>
        /// The user's 64-bit Steam ID as text. GameFuse sends it only for the signed-in player's own
        /// data: it is null for other players (use SteamName or IsSteamUser for them).
        /// </summary>
        [JsonProperty("steam_id", NullValueHandling = NullValueHandling.Ignore)]
        public string SteamId { get; internal set; }

        /// <summary>
        /// The user's name on Steam. Null when the player has no Steam account.
        /// </summary>
        [JsonProperty("steam_name", NullValueHandling = NullValueHandling.Ignore)]
        public string SteamName { get; internal set; }

        /// <summary>
        /// The address of the user's Steam avatar picture. Null when the player has no Steam account.
        /// </summary>
        [JsonProperty("steam_avatar_url", NullValueHandling = NullValueHandling.Ignore)]
        public string SteamAvatarUrl { get; internal set; }

        /// <summary>
        /// True when this player has a Steam account: SteamId or SteamName is filled.
        /// </summary>
        [JsonIgnore]
        public bool IsSteamUser => !string.IsNullOrEmpty(SteamId) || !string.IsNullOrEmpty(SteamName);

        /// <summary>
        /// The user's credits.
        /// </summary>
        [JsonProperty("credits")]
        public int Credits { get; internal set; }

        /// <summary>
        /// The user's score.
        /// </summary>
        [JsonProperty("score")]
        public double Score { get; internal set; }

        /// <summary>
        /// Indicates if this is a new user.
        /// </summary>
        [JsonProperty("is_new_user")]
        public bool IsNewUser { get; internal set; }
    }

    /// <summary>
    /// Container for a list of game rounds from API response.
    /// </summary>
    public class GameRoundListResponse
    {
        /// <summary>
        /// List of game rounds.
        /// </summary>
        [JsonProperty("game_rounds")]
        public List<GameRound> GameRounds { get; set; }

        /// <summary>
        /// Creates a new GameRoundListResponse with an empty list.
        /// </summary>
        public GameRoundListResponse()
        {
            GameRounds = new List<GameRound>();
        }
    }

    /// <summary>
    /// Response for delete operation.
    /// </summary>
    public class GameRoundDeleteResponse
    {
        /// <summary>
        /// Success message.
        /// </summary>
        [JsonProperty("message")]
        public string Message { get; set; }
    }

    /// <summary>
    /// Represents a leaderboard entry.
    /// </summary>
    public class LeaderboardEntry
    {
        /// <summary>
        /// The user's unique identifier.
        /// </summary>
        [JsonProperty("user_id")]
        public int UserId { get; internal set; }

        /// <summary>
        /// The user's display username.
        /// </summary>
        [JsonProperty("username")]
        public string Username { get; internal set; }

        /// <summary>
        /// The user's score.
        /// </summary>
        [JsonProperty("score")]
        public double Score { get; internal set; }

        /// <summary>
        /// The user's rank in the leaderboard.
        /// </summary>
        [JsonProperty("rank")]
        public int Rank { get; internal set; }

        /// <summary>
        /// Custom data associated with the leaderboard entry.
        /// </summary>
        [JsonProperty("custom_data")]
        public string CustomData { get; internal set; }

        /// <summary>
        /// CustomData as a dictionary, read the same way as LeaderboardEntryModel.MetadataDictionary.
        /// Empty when there is none or it is not a JSON object.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyDictionary<string, object> CustomDataDictionary
        {
            get { return MetadataReader.ToDictionary(CustomData); }
        }

        /// <summary>
        /// When the leaderboard entry was created.
        /// </summary>
        [JsonProperty("created_at")]
        public string CreatedAt { get; internal set; }

        /// <summary>
        /// The ID of the game round associated with this entry.
        /// </summary>
        [JsonProperty("game_round_id")]
        public int GameRoundId { get; internal set; }
    }

    /// <summary>
    /// Container for a list of leaderboard entries.
    /// </summary>
    public class LeaderboardEntries
    {
        /// <summary>
        /// The list of leaderboard entries.
        /// </summary>
        [JsonProperty("leaderboard_entries")]
        public List<LeaderboardEntry> Entries { get; set; }

        /// <summary>
        /// Creates a new LeaderboardEntries instance with an empty list.
        /// </summary>
        public LeaderboardEntries()
        {
            Entries = new List<LeaderboardEntry>();
        }
    }

    /// <summary>
    /// Represents an entry in a named leaderboard.
    /// </summary>
    public class LeaderboardEntryModel
    {
        /// <summary>
        /// User's display username.
        /// </summary>
        [JsonProperty("username")]
        public string Username { get; internal set; }

        /// <summary>
        /// Score for the leaderboard entry.
        /// </summary>
        [JsonProperty("score")]
        public double Score { get; internal set; }

        /// <summary>
        /// Name of the leaderboard within the game.
        /// </summary>
        [JsonProperty("leaderboard_name")]
        public string LeaderboardName { get; internal set; }

        /// <summary>
        /// The user ID associated with this leaderboard entry.
        /// </summary>
        [JsonProperty("game_user_id")]
        public int GameUserId { get; internal set; }

        /// <summary>
        /// Additional metadata related to the leaderboard entry, as the server sent it: usually JSON
        /// text. Use MetadataDictionary to read it.
        /// </summary>
        [JsonProperty("metadata")]
        public object Metadata { get; internal set; }

        /// <summary>
        /// The entry's extra data as a dictionary, whichever way it was saved: as an object, as JSON
        /// text (entries saved by this package), or as JSON text wrapped as text again (older entries
        /// saved by the JavaScript library). Empty when the entry has none. Whole numbers come as
        /// long, other numbers as double, nested objects as Dictionary&lt;string, object&gt; and lists
        /// as List&lt;object&gt;.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyDictionary<string, object> MetadataDictionary
        {
            get { return MetadataReader.ToDictionary(Metadata); }
        }

        /// <summary>
        /// When the leaderboard entry was created.
        /// </summary>
        [JsonProperty("created_at")]
        public string CreatedAt { get; internal set; }
    }

    /// <summary>
    /// Container for a list of leaderboard entries.
    /// </summary>
    public class LeaderboardEntriesResponse
    {
        /// <summary>
        /// List of leaderboard entries.
        /// </summary>
        [JsonProperty("leaderboard_entries")]
        public List<LeaderboardEntryModel> LeaderboardEntries { get; internal set; }

        /// <summary>
        /// Creates a new LeaderboardEntriesResponse with an empty list.
        /// </summary>
        public LeaderboardEntriesResponse()
        {
            LeaderboardEntries = new List<LeaderboardEntryModel>();
        }
    }

    /// <summary>
    /// Reads extra data ("metadata") into a dictionary whichever way the server sent it.
    /// </summary>
    internal static class MetadataReader
    {
        // JSON text wrapped as text again and again is unwrapped at most this many times.
        private const int MaxUnwraps = 5;

        /// <summary>
        /// A dictionary from an object, JSON text, or JSON text wrapped as text more than once.
        /// Never null: empty when there is nothing, or what is there is not a JSON object.
        /// </summary>
        public static Dictionary<string, object> ToDictionary(object metadata)
        {
            try
            {
                JToken token = Unwrap(metadata);
                if (token != null && token.Type == JTokenType.Object)
                {
                    return (Dictionary<string, object>)ToPlain(token);
                }
            }
            catch (Exception)
            {
                // Not readable as an object: the same as none.
            }
            return new Dictionary<string, object>();
        }

        private static JToken Unwrap(object metadata)
        {
            if (metadata == null) return null;

            JToken token = metadata as JToken;
            if (token == null)
            {
                string text = metadata as string;
                token = text != null ? new JValue(text) : JToken.FromObject(metadata);
            }

            for (int i = 0; i < MaxUnwraps && token != null && token.Type == JTokenType.String; i++)
            {
                string text = ((string)token).Trim();
                if (text.Length == 0) return null;
                token = GameFuseJson.Parse(text);
            }
            return token;
        }

        private static object ToPlain(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var dictionary = new Dictionary<string, object>();
                    foreach (JProperty property in ((JObject)token).Properties())
                    {
                        dictionary[property.Name] = ToPlain(property.Value);
                    }
                    return dictionary;
                case JTokenType.Array:
                    var list = new List<object>();
                    foreach (JToken item in token)
                    {
                        list.Add(ToPlain(item));
                    }
                    return list;
                case JTokenType.Null:
                case JTokenType.Undefined:
                    return null;
                default:
                    var value = token as JValue;
                    return value != null ? value.Value : token.ToString();
            }
        }
    }

    /// <summary>
    /// Reads a "metadata" value into Dictionary&lt;string, object&gt; when the server sends an object,
    /// and also when it sends JSON text or nothing. Values are read the way Newtonsoft reads them
    /// into a dictionary of objects, so an object the server sends reads exactly as before.
    /// It is one of GameFuseJson.ReadSettings' converters (made there in code, not named in an
    /// attribute, so code stripping in a build cannot remove it).
    /// </summary>
    internal class MetadataDictionaryConverter : JsonConverter
    {
        public override bool CanWrite { get { return false; } }

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(Dictionary<string, object>);
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return new Dictionary<string, object>();

            JToken token = JToken.Load(reader);
            if (token.Type == JTokenType.Object)
            {
                return token.ToObject<Dictionary<string, object>>();
            }
            // JSON text (or anything else): read what can be read, else empty.
            return MetadataReader.ToDictionary(token);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            throw new NotSupportedException();
        }
    }
}
