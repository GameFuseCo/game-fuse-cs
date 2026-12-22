using GameFuse.Config;
using GameFuse.Models.Shared;
using GameFuse.Services;
using GameFuse.Transport;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>
    /// The game itself: its name, description and game variables (the keys and values on the
    /// Game Variables tab of the dashboard). Uses the Game ID and API key from GameFuseSettings
    /// and needs no signed-in player, so it can be the first GameFuse call a game makes.
    /// </summary>
    public static class GameFuseGame
    {
        /// <summary>
        /// Gets the game's ID, name, description and game variables from GameFuse. Each call asks
        /// GameFuse again, so a variable changed on the dashboard shows on the next call.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The game's details.</returns>
        public static Task<GameFuseGameInfo> GetAsync(CancellationToken cancellationToken = default)
        {
            return GetAsync(null, null, cancellationToken);
        }

        /// <summary>
        /// Gets the game's ID, name, description and game variables for a Game ID and API key given
        /// here instead of in GameFuseSettings.
        /// </summary>
        /// <param name="gameId">The game's ID. Null uses GameFuseSettings.</param>
        /// <param name="gameApiKey">The game's API key. Null uses GameFuseSettings.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The game's details.</returns>
        public static Task<GameFuseGameInfo> GetAsync(string gameId, string gameApiKey, CancellationToken cancellationToken = default)
        {
            gameId ??= GameFuseSettings.Settings?.GameId;
            gameApiKey ??= GameFuseSettings.Settings?.GameApiKey;

            if (string.IsNullOrEmpty(gameId))
            {
                throw new ArgumentNullException(nameof(gameId), "Game ID must be provided explicitly or through GameFuseSettings.");
            }

            if (string.IsNullOrEmpty(gameApiKey))
            {
                throw new ArgumentNullException(nameof(gameApiKey), "Game API Key must be provided explicitly or through GameFuseSettings.");
            }

            var gameService = new GameService(new UnityWebRequestTransport());
            return gameService.GetGameAsync(gameId, gameApiKey, cancellationToken);
        }

        /// <summary>
        /// Gets the game variables by key. Empty when the game has none.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The game variables: key and value.</returns>
        public static async Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken = default)
        {
            GameFuseGameInfo game = await GetAsync(null, null, cancellationToken);
            return game.Variables;
        }
    }
}
