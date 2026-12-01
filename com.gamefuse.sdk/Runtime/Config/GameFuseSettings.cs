using UnityEngine;

namespace GameFuse.Config
{
    /// <summary>
    /// ScriptableObject for storing GameFuse configuration settings.
    /// This stores static, game-wide configuration like GameId and GameApiKey.
    /// </summary>
    [CreateAssetMenu(fileName = "GameFuseSettings", menuName = "GameFuse/Settings", order = 1)]
    public class GameFuseSettings : ScriptableObject
    {
        /// <summary>
        /// The unique identifier for your game in the GameFuse system.
        /// </summary>
        [Tooltip("The unique identifier for your game in the GameFuse system")]
        public string GameId;

        /// <summary>
        /// API key specific to your game, used primarily for sign-up/sign-in.
        /// </summary>
        [Tooltip("API key specific to your game, used primarily for sign-up/sign-in")]
        public string GameApiKey;

        /// <summary>
        /// Base URL for the GameFuse API. Change only if you're using a custom API endpoint.
        /// </summary>
        [Tooltip("Base URL for the GameFuse API. Change only if you're using a custom API endpoint")]
        public string ApiBaseUrl = "https://gamefuse.co/api/v3";

        /// <summary>
        /// Maximum number of retry attempts for failed API requests.
        /// </summary>
        [Tooltip("Maximum number of retry attempts for failed API requests")]
        [Range(0, 5)]
        public int MaxRetryAttempts = 3;

        /// <summary>
        /// Timeout for API requests in seconds.
        /// </summary>
        [Tooltip("Timeout for API requests in seconds")]
        [Range(5, 60)]
        public int RequestTimeoutSeconds = 30;

        private static GameFuseSettings _settings;
        private static bool _triedLoad;

        /// <summary>
        /// Sets your game's ID and API key from code, so you don't need a GameFuseSettings asset
        /// in a Resources folder. Call it once at start, before any other GameFuse call.
        /// </summary>
        public static GameFuseSettings Configure(string gameId, string gameApiKey, string apiBaseUrl = null)
        {
            // A new object each time, so an asset on disk is never changed.
            var settings = CreateInstance<GameFuseSettings>();
            if (_settings != null)
            {
                settings.ApiBaseUrl = _settings.ApiBaseUrl;
                settings.MaxRetryAttempts = _settings.MaxRetryAttempts;
                settings.RequestTimeoutSeconds = _settings.RequestTimeoutSeconds;
            }
            settings.GameId = gameId;
            settings.GameApiKey = gameApiKey;
            if (!string.IsNullOrEmpty(apiBaseUrl)) settings.ApiBaseUrl = apiBaseUrl;
            _settings = settings;
            return settings;
        }

        /// <summary>
        /// The settings if there are any (from Configure or a Resources asset), else null.
        /// Unlike Settings, it logs nothing and looks in Resources only once.
        /// </summary>
        internal static GameFuseSettings Current
        {
            get
            {
                if (_settings == null && !_triedLoad)
                {
                    _triedLoad = true;
                    _settings = Resources.Load<GameFuseSettings>(nameof(GameFuseSettings));
                }
                return _settings;
            }
        }

        // Also runs when entering Play mode with domain reload turned off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _settings = null;
            _triedLoad = false;
        }

        /// <summary>
        /// Access the GameFuseSettings instance loaded from Resources.
        /// </summary>
        public static GameFuseSettings Settings
        {
            get
            {
                if (_settings == null)
                {
                    _settings = Resources.Load<GameFuseSettings>(nameof(GameFuseSettings));
                    if (_settings == null)
                    {
                        Debug.LogError($"GameFuseSettings ScriptableObject not found in a Resources folder. Create one via Assets > Create > GameFuse > Settings and fill in GameId and GameApiKey, or call GameFuseSettings.Configure(gameId, gameApiKey) at start.");
                    }
                }
                return _settings;
            }
        }
    }
}