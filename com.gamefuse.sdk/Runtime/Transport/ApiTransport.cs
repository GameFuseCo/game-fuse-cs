using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse.Transport
{
    /// <summary>
    /// The part of a transport that does not depend on how the bytes travel: which HTTP method each
    /// call uses, the JSON body, the headers (the sign-in header first, then the call's own), and
    /// when a request is sent again (ApiRequestRunner). No Unity types here, so it is tested outside
    /// Unity with a transport that answers from memory (Tests~/GameFuse.Multiplayer.Tests/SteamTests.cs).
    /// UnityWebRequestTransport is the one that sends with UnityWebRequest.
    /// </summary>
    public abstract class ApiTransport : ITransportWithOptions
    {
        private readonly int _maxRetryAttempts;
        private Func<Dictionary<string, string>> _authHeaderProvider;

        /// <param name="maxRetryAttempts">How many times a request may be sent again.</param>
        internal ApiTransport(int maxRetryAttempts)
        {
            _maxRetryAttempts = maxRetryAttempts;
        }

        /// <summary>
        /// Sends the request one time and gives back what came, without reading it.
        /// </summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="jsonBody">The body as JSON text, or null for no body.</param>
        /// <param name="headers">Every header to send. Never null.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        internal abstract Task<ApiRawResponse> SendOnceAsync(string method, string path, string jsonBody, Dictionary<string, string> headers, CancellationToken cancellationToken);

        /// <summary>
        /// Waits before try number N + 1 (it is given N, starting at 1).
        /// </summary>
        internal abstract Task WaitBeforeRetryAsync(int retryCount, CancellationToken cancellationToken);

        /// <inheritdoc/>
        public Task<TResponse> GetAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("GET", path, null, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TResponse> PostAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("POST", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task PostAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            await SendAsync<EmptyResponse>("POST", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TResponse> PutAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("PUT", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task PutAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            await SendAsync<EmptyResponse>("PUT", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TResponse> DeleteAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("DELETE", path, null, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TResponse> DeleteAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("DELETE", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task DeleteAsync(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            await SendAsync<EmptyResponse>("DELETE", path, null, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<TResponse> PatchAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            return SendAsync<TResponse>("PATCH", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task PatchAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            await SendAsync<EmptyResponse>("PATCH", path, body, null, headers, cancellationToken);
        }

        /// <inheritdoc/>
        public void SetAuthHeaderProvider(Func<Dictionary<string, string>> authHeaderProvider)
        {
            _authHeaderProvider = authHeaderProvider;
        }

        /// <inheritdoc/>
        public Task<TResponse> SendAsync<TResponse>(string method, string path, object body, ApiRequestOptions options, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
        {
            // When to send a request again is decided in ApiRequestRunner: an answer that cannot be
            // read is never sent again, and only GET is sent again after a 5xx answer or no answer.
            // With NoRetry the request is sent one time, whatever comes back.
            Func<string, TResponse> read = null;
            if (typeof(TResponse) == typeof(EmptyResponse))
            {
                read = _ => (TResponse)(object)new EmptyResponse();
            }

            int maxRetryAttempts = options != null && options.NoRetry ? 0 : _maxRetryAttempts;

            return ApiRequestRunner.RunAsync<TResponse>(
                method,
                () => SendOnceAsync(method, path, body != null ? JsonConvert.SerializeObject(body) : null, AllHeaders(headers), cancellationToken),
                retryCount => WaitBeforeRetryAsync(retryCount, cancellationToken),
                maxRetryAttempts,
                read,
                cancellationToken);
        }

        // The sign-in header first, then the headers of this call (which win when both name the same header).
        private Dictionary<string, string> AllHeaders(Dictionary<string, string> headers)
        {
            var all = new Dictionary<string, string>();

            if (_authHeaderProvider != null)
            {
                Dictionary<string, string> authHeaders = _authHeaderProvider();
                if (authHeaders != null)
                {
                    foreach (var header in authHeaders) all[header.Key] = header.Value;
                }
            }

            if (headers != null)
            {
                foreach (var header in headers) all[header.Key] = header.Value;
            }

            return all;
        }

        /// <summary>
        /// Empty response type for void methods.
        /// </summary>
        private class EmptyResponse { }
    }
}
