using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse
{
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
