using GameFuse.Models.Shared;
using GameFuse.Transport;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse.Services
{
    /// <summary>
    /// Service for what GameFuse knows about the game itself: its name, description and game variables.
    /// </summary>
    public class GameService
    {
        private readonly ITransport _transport;

        /// <summary>
        /// Creates a new instance of the GameService.
        /// </summary>
        /// <param name="transport">The transport to use for API requests.</param>
        public GameService(ITransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Gets the game's ID, name, description and game variables. Needs no signed-in player.
        /// </summary>
        /// <param name="gameId">The game's ID.</param>
        /// <param name="gameApiKey">The game's API key.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The game's details.</returns>
        public async Task<GameFuseGameInfo> GetGameAsync(string gameId, string gameApiKey, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(gameId)) throw new ArgumentNullException(nameof(gameId));
            if (string.IsNullOrEmpty(gameApiKey)) throw new ArgumentNullException(nameof(gameApiKey));

            // API Path: GET /api/v3/games/verify
            string path = $"games/verify?game_id={Uri.EscapeDataString(gameId)}&game_token={Uri.EscapeDataString(gameApiKey)}";
            GameFuseGameInfo game = await _transport.GetAsync<GameFuseGameInfo>(path, null, cancellationToken);
            return game ?? new GameFuseGameInfo();
        }
    }
}
