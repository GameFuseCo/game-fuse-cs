using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>One server that helps two players find a way to each other (a STUN server), or
    /// passes their data on when they cannot connect directly (a TURN server, with Username and
    /// Credential). GameFuse gives a STUN list; pass your own in GameFuseP2POptions.IceServers.</summary>
    public class GameFuseP2PIceServer
    {
        public string[] Urls;
        public string Username;
        public string Credential;

        public GameFuseP2PIceServer()
        {
        }

        public GameFuseP2PIceServer(params string[] urls)
        {
            Urls = urls;
        }
    }

    /// <summary>One direct connection to another player: a WebRTC peer connection with one data
    /// channel, label "gf", reliable and ordered. GameFuseP2PMultiplayer uses it for transport
    /// "direct". In Unity it is made with the com.unity.webrtc package (or the browser's
    /// RTCPeerConnection in WebGL builds); tests can pass their own through
    /// GameFuseP2POptions.PeerFactory.
    ///
    /// There is no trickle: CreateOffer and CreateAnswer wait until the addresses are gathered
    /// (at most 3 seconds, then they give what there is) and return one complete SDP.</summary>
    public interface IGameFuseP2PPeer
    {
        /// <summary>The side that asks (the client): makes the data channel and the offer.</summary>
        Task<string> CreateOffer();

        /// <summary>The side that answers (the host): takes the offer and makes the answer.</summary>
        Task<string> CreateAnswer(string offerSdp);

        /// <summary>The side that asked: takes the answer.</summary>
        Task SetAnswer(string answerSdp);

        /// <summary>Sends one text message on the data channel. Does nothing when it is not open.</summary>
        void Send(string text);

        /// <summary>Closes the connection. No more events after this.</summary>
        void Close();

        /// <summary>"open" (the data channel is open), "closed" (the data channel closed),
        /// "disconnected", "connected" and "failed" (the connection's own state).</summary>
        Action<string> OnState { get; set; }

        /// <summary>One text message from the other side.</summary>
        Action<string> OnMessage { get; set; }
    }

    /// <summary>Makes the peer connections of a GameFuseP2PMultiplayer.</summary>
    public interface IGameFuseP2PPeerFactory
    {
        IGameFuseP2PPeer Create(IList<GameFuseP2PIceServer> iceServers);
    }

    /// <summary>What GameFuse answered to one HTTP call.</summary>
    public class GameFuseP2PHttpAnswer
    {
        public int Status;
        public string Text;
    }

    /// <summary>How a GameFuseP2PMultiplayer calls GameFuse. Default: HttpClient. Unity WebGL
    /// builds have no HttpClient, so there GameFuseP2PMultiplayerUnity.Create() sets one made
    /// with UnityWebRequest. Send throws only when GameFuse could not be reached.</summary>
    public interface IGameFuseP2PHttp
    {
        /// <summary>method is "GET" or "POST". bodyJson is null for no body. headers may be null.</summary>
        Task<GameFuseP2PHttpAnswer> Send(string method, string url, string bodyJson, IDictionary<string, string> headers);
    }

    /// <summary>The default IGameFuseP2PHttp: .NET's HttpClient.</summary>
    public class GameFuseP2PHttpClient : IGameFuseP2PHttp
    {
        private const int TimeoutMs = 30000;
        private readonly HttpClient http;

        public GameFuseP2PHttpClient(HttpMessageHandler handler = null)
        {
            http = handler != null ? new HttpClient(handler, false) : new HttpClient();
            http.Timeout = Timeout.InfiniteTimeSpan;
            // gamefuse.co answers 403 to a request with no User-Agent, and HttpClient sends none of its own.
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "GameFuse-Unity-Multiplayer");
        }

        public async Task<GameFuseP2PHttpAnswer> Send(string method, string url, string bodyJson, IDictionary<string, string> headers)
        {
            using (var limit = new CancellationTokenSource(TimeoutMs))
            using (var message = new HttpRequestMessage(method == "GET" ? HttpMethod.Get : HttpMethod.Post, url))
            {
                if (bodyJson != null) message.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                if (headers != null) foreach (var header in headers) message.Headers.TryAddWithoutValidation(header.Key, header.Value);
                using (var response = await http.SendAsync(message, limit.Token).ConfigureAwait(false))
                {
                    var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return new GameFuseP2PHttpAnswer { Status = (int)response.StatusCode, Text = text };
                }
            }
        }
    }
}
