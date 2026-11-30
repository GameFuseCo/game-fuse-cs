using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameFuseCSharp
{
    /// <summary>Class <c>GameFusePlayerPrefsStorage</c> keeps the multiplayer guest token and
    /// resume data in PlayerPrefs, so a guest keeps their player between runs.</summary>
    public class GameFusePlayerPrefsStorage : IGameFuseMultiplayerStorage
    {
        public string GetItem(string key)
        {
            return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
        }

        public void SetItem(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }

        public void RemoveItem(string key)
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
        }
    }

    /// <summary>Class <c>GameFuseMultiplayerDispatcher</c> runs multiplayer events on Unity's
    /// main thread: every Update it calls DispatchEvents() on each GameFuseMultiplayer made by
    /// GameFuseMultiplayerUnity.Create(). It is created for you and survives scene loads.</summary>
    public class GameFuseMultiplayerDispatcher : MonoBehaviour
    {
        private static GameFuseMultiplayerDispatcher _instance;
        private readonly List<GameFuseMultiplayer> clients = new List<GameFuseMultiplayer>();

        internal static void Register(GameFuseMultiplayer client)
        {
            if (_instance == null)
            {
                var go = new GameObject("GameFuseMultiplayerDispatcher");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<GameFuseMultiplayerDispatcher>();
            }
            if (!_instance.clients.Contains(client)) _instance.clients.Add(client);
        }

        /// <summary>Stops pumping events for a client you no longer use.</summary>
        public static void Unregister(GameFuseMultiplayer client)
        {
            if (_instance != null) _instance.clients.Remove(client);
        }

        private void Update()
        {
            for (int i = 0; i < clients.Count; i++) clients[i].DispatchEvents();
        }
    }

    /// <summary>Class <c>GameFuseMultiplayerUnity</c> makes a GameFuseMultiplayer for a Unity
    /// game: it takes the game id and token from GameFuse.SetUpGame, keeps the guest token in
    /// PlayerPrefs, runs events on the main thread, and signs in as the current GameFuseUser if
    /// one is signed in.
    /// <code>
    /// var mp = GameFuseMultiplayerUnity.Create();
    /// if (!mp.IsSignedIn) await mp.SignInAsGuest();
    /// var room = await mp.JoinQueue("1v1", new Dictionary&lt;string, object&gt; { { "clientVersion", "1" } });
    /// </code>
    /// Not for WebGL builds: System.Net.WebSockets.ClientWebSocket does not run there.</summary>
    public static class GameFuseMultiplayerUnity
    {
        /// <summary>Call after GameFuse.SetUpGame has finished. apiUrl defaults to the GameFuse
        /// address the rest of the SDK uses.</summary>
        public static GameFuseMultiplayer Create(bool autoReconnect = true, string apiUrl = null)
        {
            if (GameFuse.Instance == null || string.IsNullOrEmpty(GameFuse.GetGameId()))
            {
                throw new InvalidOperationException("Set up GameFuse first: GameFuse.SetUpGame(gameId, gameToken, callback), then make the multiplayer client in the callback.");
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            Debug.LogWarning("GameFuse multiplayer: the C# client uses System.Net.WebSockets.ClientWebSocket, which does not work in WebGL builds.");
#endif
            var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions
            {
                GameId = GameFuse.GetGameId(),
                GameToken = GameFuse.GetGameToken(),
                ApiUrl = apiUrl ?? ApiUrlFromBaseUrl(GameFuse.GetBaseURL()),
                AutoReconnect = autoReconnect,
                Storage = new GameFusePlayerPrefsStorage(),
                DispatchImmediately = false,
                OnListenerError = Debug.LogException,
            });
            GameFuseMultiplayerDispatcher.Register(mp);
            UseGameFuseUser(mp);
            return mp;
        }

        /// <summary>Plays as the signed-in GameFuseUser (useToken with their authentication token).
        /// Returns false if nobody is signed in.</summary>
        public static bool UseGameFuseUser(this GameFuseMultiplayer mp)
        {
            var user = GameFuseUser.CurrentUser;
            if (user == null || !user.IsSignedIn() || string.IsNullOrEmpty(user.GetAuthenticationToken())) return false;
            mp.UseToken(user.GetAuthenticationToken());
            return true;
        }

        // "https://gamefuse.co/api/v2" -> "https://gamefuse.co"
        private static string ApiUrlFromBaseUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return GameFuseMultiplayer.DefaultApiUrl;
            var at = baseUrl.IndexOf("/api/", StringComparison.Ordinal);
            return at > 0 ? baseUrl.Substring(0, at) : baseUrl.TrimEnd('/');
        }
    }
}
