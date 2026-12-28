using System;

namespace GameFuse
{
    /// <summary>
    /// Helpers for signing in with Steam. The SDK does not use Steamworks itself: the game gets the
    /// ticket from Steamworks and passes it to GameFuseUser.SignInWithSteamAsync (or to LinkSteamAsync
    /// on a player who is already signed in).
    /// </summary>
    public static class GameFuseSteam
    {
        /// <summary>The identity GameFuse expects when none is given: pass it to GetAuthTicketForWebApi.</summary>
        public const string DefaultIdentity = "gamefuse";

        /// <summary>
        /// SteamFriendsResponse.SteamFriendsUnavailable: the signed-in player has no Steam account linked.
        /// </summary>
        public const string NotSteamPlayer = "not_steam_player";

        /// <summary>
        /// SteamFriendsResponse.SteamFriendsUnavailable: the game has no Steam App ID and Web API key on the GameFuse dashboard.
        /// </summary>
        public const string SteamNotSetUp = "steam_not_set_up";

        /// <summary>
        /// The values of GameFuseApiException.ApiErrorCode that the Steam calls give. The text in
        /// Message may change; these codes stay the same.
        /// </summary>
        public static class ErrorCodes
        {
            /// <summary>404: the Game ID or Game API Key is wrong.</summary>
            public const string GameNotFound = "game_not_found";
            /// <summary>402: the game is disabled.</summary>
            public const string GameDisabled = "game_disabled";
            /// <summary>422: the game has no Steam App ID and Web API key on the GameFuse dashboard.</summary>
            public const string SteamNotSetUp = "steam_not_set_up";
            /// <summary>422: the ticket is not hex text.</summary>
            public const string SteamBadTicketFormat = "steam_bad_ticket_format";
            /// <summary>422: the identity is not one Steam takes.</summary>
            public const string SteamBadIdentity = "steam_bad_identity";
            /// <summary>422: Steam refused the game's Web API key. It must be a Steamworks publisher Web API key.</summary>
            public const string SteamKeyRefused = "steam_key_refused";
            /// <summary>401: Steam refused the ticket.</summary>
            public const string SteamTicketRefused = "steam_ticket_refused";
            /// <summary>401: GameFuse has already had this ticket. Ask Steam for a new one.</summary>
            public const string SteamTicketReused = "steam_ticket_reused";
            /// <summary>503: too many Steam calls are running. Try again after RetryAfterSeconds.</summary>
            public const string SteamBusy = "steam_busy";
            /// <summary>503: Steam could not be reached. Try again after RetryAfterSeconds.</summary>
            public const string SteamUnavailable = "steam_unavailable";
            /// <summary>409 (LinkSteamAsync): that Steam account already has another player in this game.</summary>
            public const string SteamAlreadyLinked = "steam_already_linked";
            /// <summary>409 (LinkSteamAsync): this player is linked to a different Steam account.</summary>
            public const string PlayerAlreadyLinked = "player_already_linked";
        }

        private const string HexDigits = "0123456789abcdef";

        /// <summary>
        /// Turns the ticket bytes Steamworks gives into the hex text GameFuse takes.
        /// With Steamworks.NET: TicketToHex(response.m_rgubTicket, response.m_cubTicket).
        /// </summary>
        /// <param name="ticket">The ticket bytes. The array may be longer than the ticket.</param>
        /// <param name="length">How many bytes of the array are the ticket.</param>
        /// <returns>The ticket as lowercase hex text, two characters per byte.</returns>
        public static string TicketToHex(byte[] ticket, int length)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            if (length < 0 || length > ticket.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(length), "Length must be between 0 and the size of the ticket array.");
            }

            var hex = new char[length * 2];
            for (int i = 0; i < length; i++)
            {
                hex[i * 2] = HexDigits[ticket[i] >> 4];
                hex[i * 2 + 1] = HexDigits[ticket[i] & 0xF];
            }
            return new string(hex);
        }

        /// <summary>
        /// Turns a whole ticket byte array into the hex text GameFuse takes.
        /// </summary>
        /// <param name="ticket">The ticket bytes.</param>
        /// <returns>The ticket as lowercase hex text, two characters per byte.</returns>
        public static string TicketToHex(byte[] ticket)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            return TicketToHex(ticket, ticket.Length);
        }
    }
}
