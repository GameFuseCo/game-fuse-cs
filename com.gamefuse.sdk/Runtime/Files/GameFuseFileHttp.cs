using System.Collections.Generic;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>What one GET answered. Status is 0 when the server could not be reached.</summary>
    internal class GameFuseFileHttpResponse
    {
        public long Status;
        public byte[] Body;
        public string ETag;
        public string RetryAfter;
    }

    /// <summary>Does the GET requests for GameFuseFileDownloader. Unity uses UnityWebRequest; tests
    /// use a fake. timeoutSeconds 0 means no time limit.</summary>
    internal interface IGameFuseFileHttp
    {
        Task<GameFuseFileHttpResponse> Get(string url, Dictionary<string, string> headers, int timeoutSeconds);
    }
}
