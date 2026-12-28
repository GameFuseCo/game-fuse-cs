using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using GameFuse.Exceptions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GameFuse.Transport
{
    /// <summary>
    /// Represents an error response from the GameFuse API.
    /// </summary>
    internal class ApiErrorResponse
    {
        /// <summary>
        /// The error message returned by the API.
        /// </summary>
        [JsonProperty("message")]
        public string Message { get; set; }

        /// <summary>
        /// The error code returned by the API, if available.
        /// </summary>
        [JsonProperty("code")]
        public string Code { get; set; }

        /// <summary>
        /// Additional error details, if available.
        /// </summary>
        [JsonProperty("details")]
        public string Details { get; set; }

        /// <summary>
        /// Creates a user-friendly error message from the API error response.
        /// </summary>
        /// <returns>A user-friendly error message.</returns>
        public string ToUserFriendlyMessage()
        {
            if (!string.IsNullOrEmpty(Details))
            {
                return $"{Message}: {Details}";
            }
            return Message;
        }
    }

    /// <summary>
    /// Helper class for handling HTTP response status codes.
    /// </summary>
    internal static class HttpResponseHandler
    {
        /// <summary>
        /// Determines whether the HTTP status code indicates a successful response.
        /// </summary>
        /// <param name="statusCode">The HTTP status code.</param>
        /// <returns>True if the status code indicates success, false otherwise.</returns>
        public static bool IsSuccessStatusCode(HttpStatusCode statusCode)
        {
            int code = (int)statusCode;
            return code >= 200 && code < 300;
        }

        /// <summary>
        /// Determines whether a failed request should be retried based on the status code.
        /// </summary>
        /// <param name="statusCode">The HTTP status code.</param>
        /// <returns>True if the request should be retried, false otherwise.</returns>
        public static bool ShouldRetry(HttpStatusCode statusCode)
        {
            // Retry on server errors (5xx) and specific client errors
            switch (statusCode)
            {
                case HttpStatusCode.RequestTimeout:
                case HttpStatusCode.BadGateway:
                case HttpStatusCode.ServiceUnavailable:
                case HttpStatusCode.GatewayTimeout:
                    return true;
                default:
                    return (int)statusCode >= 500;
            }
        }
    }

    /// <summary>
    /// How every answer from the GameFuse API is turned into objects.
    /// </summary>
    internal static class GameFuseJson
    {
        /// <summary>
        /// A null in the answer leaves the property at its default instead of failing, so
        /// "place": null reads as 0 and a missing list stays an empty list.
        /// </summary>
        public static readonly JsonSerializerSettings ReadSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            // Extra data ("metadata") that came as JSON text instead of an object still reads.
            Converters = { new GameFuse.Models.Shared.MetadataDictionaryConverter() }
        };

        /// <summary>
        /// Reads an answer into an object. Empty text gives null (or the type's default).
        /// </summary>
        public static T Read<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return default(T);
            return JsonConvert.DeserializeObject<T>(json, ReadSettings);
        }

        /// <summary>
        /// Parses JSON text without changing text that looks like a date into a date.
        /// </summary>
        public static JToken Parse(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
            {
                JToken token = JToken.ReadFrom(reader);
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment) throw new JsonReaderException("More text after the JSON value.");
                }
                return token;
            }
        }
    }

    /// <summary>
    /// Reads the error text out of a failed answer. The GameFuse API sends errors as plain text
    /// ("Invalid email or password") or as JSON ({"error": "..."} or {"message": "..."}), and the
    /// Steam calls add a code that stays the same: {"error": "...", "code": "steam_ticket_refused"}.
    /// </summary>
    internal static class ApiErrorReader
    {
        private const int MaxLength = 1000;

        /// <summary>
        /// The server's error text, or null when the answer has none (empty, or a web page).
        /// </summary>
        public static string TextFrom(string body)
        {
            return TextFrom(body, out _);
        }

        /// <summary>
        /// The server's error text and, when the answer is JSON with a "code", that code.
        /// </summary>
        public static string TextFrom(string body, out string code)
        {
            code = null;
            if (string.IsNullOrEmpty(body)) return null;
            string text = body.Trim();
            if (text.Length == 0) return null;

            char first = text[0];
            if (first == '{' || first == '[' || first == '"')
            {
                try
                {
                    string fromJson = FromToken(GameFuseJson.Parse(text), ref code);
                    return Shorten(fromJson);
                }
                catch (Exception)
                {
                    // Not JSON after all: use it as plain text below.
                }
            }

            // A web page (an HTML error page from a proxy, for example) is not an error text.
            if (first == '<') return null;
            return Shorten(text);
        }

        /// <summary>
        /// The exception for a failed answer: its Message is the server's text when there is one.
        /// </summary>
        /// <param name="statusCode">The HTTP status code of the answer.</param>
        /// <param name="body">The body of the answer.</param>
        /// <param name="retryAfter">The Retry-After header of the answer, or null.</param>
        public static GameFuseApiException ToException(HttpStatusCode statusCode, string body, string retryAfter = null)
        {
            string text = TextFrom(body, out string code);
            string message = string.IsNullOrEmpty(text) ? $"Request failed with status: {statusCode}" : text;

            GameFuseApiException exception;
            switch (statusCode)
            {
                case HttpStatusCode.Unauthorized:
                    exception = new GameFuseNotAuthenticatedException(text);
                    break;
                case HttpStatusCode.Forbidden:
                    exception = new GameFuseForbiddenException(message);
                    break;
                case HttpStatusCode.NotFound:
                    exception = new GameFuseNotFoundException(message);
                    break;
                default:
                    exception = new GameFuseApiException(message, statusCode, code);
                    break;
            }
            // Every kind of exception carries the code, also the 401, 403 and 404 ones.
            exception.ApiErrorCode = code;
            exception.RetryAfterSeconds = SecondsFrom(retryAfter);
            exception.ResponseBody = body;
            return exception;
        }

        /// <summary>
        /// The seconds of a Retry-After header. Null when there is none or it is not a whole number of seconds.
        /// </summary>
        public static int? SecondsFrom(string retryAfter)
        {
            if (string.IsNullOrEmpty(retryAfter)) return null;
            int seconds;
            if (!int.TryParse(retryAfter.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seconds)) return null;
            return seconds;
        }

        private static string FromToken(JToken token, ref string code)
        {
            if (token == null) return null;
            if (token.Type == JTokenType.String) return (string)token;
            if (token.Type == JTokenType.Array) return Join(token);
            if (token.Type != JTokenType.Object) return null;

            var json = (JObject)token;
            JToken codeToken = json["code"];
            if (codeToken != null && (codeToken.Type == JTokenType.String || codeToken.Type == JTokenType.Integer)) code = codeToken.ToString();

            string text = Join(json["error"]) ?? Join(json["message"]) ?? Join(json["errors"]);
            if (text == null) return null;

            string details = Join(json["details"]);
            return string.IsNullOrEmpty(details) ? text : $"{text}: {details}";
        }

        // Text as it is; a list as "a; b"; an object ({"email": ["is taken"]}) as "email is taken".
        private static string Join(JToken token)
        {
            if (token == null) return null;
            switch (token.Type)
            {
                case JTokenType.Null:
                case JTokenType.Undefined:
                    return null;
                case JTokenType.String:
                    string text = ((string)token).Trim();
                    return text.Length == 0 ? null : text;
                case JTokenType.Array:
                    var parts = new List<string>();
                    foreach (JToken item in token)
                    {
                        string part = Join(item);
                        if (part != null) parts.Add(part);
                    }
                    return parts.Count == 0 ? null : string.Join("; ", parts);
                case JTokenType.Object:
                    var lines = new List<string>();
                    foreach (JProperty property in ((JObject)token).Properties())
                    {
                        string value = Join(property.Value);
                        if (value != null) lines.Add($"{property.Name} {value}");
                    }
                    return lines.Count == 0 ? null : string.Join("; ", lines);
                default:
                    return token.ToString();
            }
        }

        private static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            return text.Length > MaxLength ? text.Substring(0, MaxLength) : text;
        }
    }
}
