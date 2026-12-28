using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using GameFuse.Config;
using UnityEngine;
using UnityEngine.Networking;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseP2PMultiplayerUnity</c> makes a GameFuseP2PMultiplayer for a
    /// Unity game: it takes the game id and API key from GameFuseSettings, keeps the guest token
    /// in PlayerPrefs, runs events on the main thread, and signs in as the current GameFuseUser
    /// if one is signed in.
    /// <code>
    /// var p2p = GameFuseP2PMultiplayerUnity.Create();
    /// if (!p2p.IsSignedIn) await p2p.SignInAsGuest();
    /// var session = await p2p.JoinQueue("1v1", maxPlayers: 2, clientVersion: "1");
    /// </code>
    /// When the game's Multiplayer tab is set to P2P, players connect directly and the game
    /// needs the com.unity.webrtc package (not in WebGL builds: there the browser does it).
    /// When it is set to relay, nothing more is needed. Call it, and the session's methods,
    /// on the main thread.</summary>
    public static class GameFuseP2PMultiplayerUnity
    {
        /// <summary>True when direct connections can be made in this build: the com.unity.webrtc
        /// package is installed, or this is a WebGL build.</summary>
        public static bool CanConnectDirectly
        {
            get { return MakePeerFactory() != null; }
        }

        /// <summary>Needs your game id and API key: a GameFuseSettings asset in a Resources folder, or
        /// GameFuseSettings.Configure(gameId, gameApiKey) called first. apiUrl defaults to the GameFuse
        /// address the rest of the SDK uses. iceServers: your own STUN and TURN servers for direct
        /// connections; leave it null to use the ones GameFuse gives.</summary>
        public static GameFuseP2PMultiplayer Create(string apiUrl = null, IList<GameFuseP2PIceServer> iceServers = null)
        {
            var settings = GameFuseSettings.Current;
            if (settings == null || string.IsNullOrEmpty(settings.GameId) || string.IsNullOrEmpty(settings.GameApiKey))
            {
                throw new InvalidOperationException("Set your game id and API key first: make a GameFuseSettings asset (Assets > Create > GameFuse > Settings) in a Resources folder, or call GameFuseSettings.Configure(gameId, gameApiKey).");
            }
            var p2p = new GameFuseP2PMultiplayer(UnityOptions(new GameFuseP2POptions
            {
                GameId = settings.GameId,
                GameToken = settings.GameApiKey,
                ApiUrl = apiUrl ?? ApiUrlFromBaseUrl(settings.ApiBaseUrl),
                IceServers = iceServers,
            }));
            GameFuseMultiplayerDispatcher.Register(p2p);
            UseGameFuseUser(p2p);
            return p2p;
        }

        /// <summary>Fills in what a GameFuseP2PMultiplayer needs in Unity, where the options leave it
        /// empty: PlayerPrefs for the guest token, UnityWebRequest and the player loop for calls and
        /// waits (so everything runs on the main thread, in WebGL builds too), the peer connections,
        /// and Debug.LogException for a listener that throws. Create() calls it for you; it is here
        /// for a client you make yourself with new GameFuseP2PMultiplayer(options), which must
        /// then call DispatchEvents() every frame.</summary>
        public static GameFuseP2POptions UnityOptions(GameFuseP2POptions options)
        {
            // The dispatcher must exist before the browser sends its first answer to it (WebGL).
            GameFuseMultiplayerDispatcher.EnsureExists();
            if (options.Storage == null) options.Storage = new GameFusePlayerPrefsStorage();
            if (options.OnListenerError == null) options.OnListenerError = Debug.LogException;
            if (options.Http == null) options.Http = new GameFuseP2PUnityHttp();
            if (options.Delay == null) options.Delay = GameFuseP2PUnityTime.Delay;
            if (options.PeerFactory == null) options.PeerFactory = MakePeerFactory();
#if UNITY_WEBGL && !UNITY_EDITOR
            if (options.Bridge == null) options.Bridge = new GameFuseMultiplayerWebGL(); // relay: the browser's WebSocket and fetch
#endif
            return options;
        }

        private static IGameFuseP2PPeerFactory MakePeerFactory()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new GameFuseP2PBrowserPeers(new GameFuseP2PWebGL());
#elif GAMEFUSE_UNITY_WEBRTC
            return new GameFuseP2PUnityWebRtcPeers();
#else
            return null; // joining a direct game then says: add com.unity.webrtc
#endif
        }

        /// <summary>Plays as the signed-in GameFuseUser (UseToken with their authentication token).
        /// Returns false if nobody is signed in.</summary>
        public static bool UseGameFuseUser(this GameFuseP2PMultiplayer p2p)
        {
            var user = GameFuseUser.CurrentUser;
            if (user == null || string.IsNullOrEmpty(user.AuthenticationToken)) return false;
            p2p.UseToken(user.AuthenticationToken);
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

    /// <summary>Calls GameFuse with UnityWebRequest (works on every platform, WebGL included).</summary>
    internal sealed class GameFuseP2PUnityHttp : IGameFuseP2PHttp
    {
        public Task<GameFuseP2PHttpAnswer> Send(string method, string url, string bodyJson, IDictionary<string, string> headers)
        {
            var done = new TaskCompletionSource<GameFuseP2PHttpAnswer>();
            var request = new UnityWebRequest(url, method);
            request.downloadHandler = new DownloadHandlerBuffer();
            if (bodyJson != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(bodyJson));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if (headers != null) foreach (var header in headers) request.SetRequestHeader(header.Key, header.Value);
            request.timeout = 30;
            request.SendWebRequest().completed += operation =>
            {
                try
                {
                    if (request.responseCode <= 0) done.TrySetException(new InvalidOperationException(request.error ?? "No answer."));
                    else done.TrySetResult(new GameFuseP2PHttpAnswer { Status = (int)request.responseCode, Text = request.downloadHandler.text });
                }
                finally
                {
                    request.Dispose();
                }
            };
            return done.Task;
        }
    }

    /// <summary>Waits on Unity's player loop, in real time (Task.Delay never finishes in WebGL builds).</summary>
    internal static class GameFuseP2PUnityTime
    {
        public static Task Delay(int milliseconds)
        {
            var done = new TaskCompletionSource<bool>();
            GameFuseMultiplayerDispatcher.Instance.StartCoroutine(After(milliseconds, done));
            return done.Task;
        }

        private static IEnumerator After(int milliseconds, TaskCompletionSource<bool> done)
        {
            yield return new WaitForSecondsRealtime(milliseconds / 1000f);
            done.TrySetResult(true);
        }
    }
}
