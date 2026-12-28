using System;
using System.Collections.Generic;
using GameFuse.Config;
using UnityEngine;

namespace GameFuse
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

        // The GameObject's name is what GameFuseMultiplayerWebGL.jslib sends to: keep them the same.
        internal static void EnsureExists()
        {
            if (_instance != null) return;
            var go = new GameObject("GameFuseMultiplayerDispatcher");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GameFuseMultiplayerDispatcher>();
        }

        internal static void Register(GameFuseMultiplayer client)
        {
            EnsureExists();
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
            for (int i = 0; i < p2pClients.Count; i++) p2pClients[i].DispatchEvents();
        }

        #region P2P Multiplayer
        private readonly List<GameFuseP2PMultiplayer> p2pClients = new List<GameFuseP2PMultiplayer>();

        internal static GameFuseMultiplayerDispatcher Instance
        {
            get
            {
                EnsureExists();
                return _instance;
            }
        }

        internal static void Register(GameFuseP2PMultiplayer client)
        {
            EnsureExists();
            if (!_instance.p2pClients.Contains(client)) _instance.p2pClients.Add(client);
        }

        // The game is closing: every P2P session leaves and closes its connections.
        private void OnApplicationQuit()
        {
            foreach (var client in new List<GameFuseP2PMultiplayer>(p2pClients))
            {
                try { client.Quit(); } catch (System.Exception) { }
            }
        }

        /// <summary>Stops pumping events for a P2P client you no longer use.</summary>
        public static void Unregister(GameFuseP2PMultiplayer client)
        {
            if (_instance != null) _instance.p2pClients.Remove(client);
        }

        /// <summary>WebGL: answers and events of the browser's peer connections, from GameFuseP2PWebGL.jslib (Unity's SendMessage calls this).</summary>
        public void OnP2PPeerEvent(string json)
        {
            GameFuseP2PBrowserPeers.Receive(json);
        }
        #endregion

        /// <summary>WebGL: answers and room events from GameFuseMultiplayerWebGL.jslib (Unity's SendMessage calls this).</summary>
        public void OnBridgeEvent(string json)
        {
            GameFuseMultiplayerBridgeEvents.Receive(json);
        }
    }

    /// <summary>Class <c>GameFuseMultiplayerUnity</c> makes a GameFuseMultiplayer for a Unity
    /// game: it takes the game id and API key from GameFuseSettings, keeps the guest token in
    /// PlayerPrefs, runs events on the main thread, and signs in as the current GameFuseUser if
    /// one is signed in.
    /// <code>
    /// var mp = GameFuseMultiplayerUnity.Create();
    /// if (!mp.IsSignedIn) await mp.SignInAsGuest();
    /// var room = await mp.JoinQueue("1v1", new Dictionary&lt;string, object&gt; { { "clientVersion", "1" } });
    /// </code>
    /// Works on desktop, mobile, the editor and WebGL. In WebGL builds (no threads, ClientWebSocket or
    /// HttpClient) the networking goes through the browser's own WebSocket and fetch instead,
    /// via GameFuseMultiplayerWebGL.jslib; your code stays the same.</summary>
    public static class GameFuseMultiplayerUnity
    {
        /// <summary>Needs your game id and API key: a GameFuseSettings asset in a Resources folder, or
        /// GameFuseSettings.Configure(gameId, gameApiKey) called first. apiUrl defaults to the GameFuse
        /// address the rest of the SDK uses.</summary>
        public static GameFuseMultiplayer Create(bool autoReconnect = true, string apiUrl = null)
        {
            var settings = GameFuseSettings.Current;
            if (settings == null || string.IsNullOrEmpty(settings.GameId) || string.IsNullOrEmpty(settings.GameApiKey))
            {
                throw new InvalidOperationException("Set your game id and API key first: make a GameFuseSettings asset (Assets > Create > GameFuse > Settings) in a Resources folder, or call GameFuseSettings.Configure(gameId, gameApiKey).");
            }
            // The dispatcher must exist before the WebGL bridge sends its first answer to it.
            GameFuseMultiplayerDispatcher.EnsureExists();
            var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions
            {
                GameId = settings.GameId,
                GameToken = settings.GameApiKey,
                ApiUrl = apiUrl ?? ApiUrlFromBaseUrl(settings.ApiBaseUrl),
                AutoReconnect = autoReconnect,
                Storage = new GameFusePlayerPrefsStorage(),
                DispatchImmediately = false,
                OnListenerError = Debug.LogException,
#if UNITY_WEBGL && !UNITY_EDITOR
                Bridge = new GameFuseMultiplayerWebGL(),   // the browser's WebSocket and fetch
#endif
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
            if (user == null || string.IsNullOrEmpty(user.AuthenticationToken)) return false;
            mp.UseToken(user.AuthenticationToken);
            return true;
        }

        // "https://gamefuse.co/api/v3" -> "https://gamefuse.co"
        private static string ApiUrlFromBaseUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return GameFuseMultiplayer.DefaultApiUrl;
            var at = baseUrl.IndexOf("/api/", StringComparison.Ordinal);
            return at > 0 ? baseUrl.Substring(0, at) : baseUrl.TrimEnd('/');
        }
    }
}
