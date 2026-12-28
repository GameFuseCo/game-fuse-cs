using GameFuse.Config;
using GameFuse.Exceptions;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace GameFuse.Transport
{
    /// <summary>
    /// Implementation of ITransport that uses UnityWebRequest for HTTP communication.
    /// The HTTP method of each call, the headers and when a request is sent again are in ApiTransport.
    /// </summary>
    public class UnityWebRequestTransport : ApiTransport
    {
        private readonly string _baseUrl;
        private readonly int _requestTimeoutSeconds;

        /// <summary>
        /// Creates a new instance of UnityWebRequestTransport.
        /// </summary>
        /// <param name="baseUrl">The base URL for API requests. If null, uses the value from GameFuseSettings.</param>
        /// <param name="maxRetryAttempts">Maximum number of retry attempts for failed requests. If null, uses the value from GameFuseSettings.</param>
        /// <param name="requestTimeoutSeconds">Timeout for requests in seconds. If null, uses the value from GameFuseSettings.</param>
        public UnityWebRequestTransport(string baseUrl = null, int? maxRetryAttempts = null, int? requestTimeoutSeconds = null)
            : base(maxRetryAttempts ?? GameFuseSettings.Settings?.MaxRetryAttempts ?? 3)
        {
            GameFuseSettings settings = GameFuseSettings.Settings;

            _baseUrl = baseUrl ?? settings?.ApiBaseUrl ?? "https://gamefuse.co/api/v3";
            _requestTimeoutSeconds = requestTimeoutSeconds ?? settings?.RequestTimeoutSeconds ?? 30;
        }

        /// <summary>
        /// Sends the request one time and gives back what came, without reading it.
        /// </summary>
        internal override async Task<ApiRawResponse> SendOnceAsync(string method, string path, string jsonBody, Dictionary<string, string> headers, CancellationToken cancellationToken)
        {
            using (UnityWebRequest request = CreateRequest(method, path, jsonBody, headers))
            {
                // Set timeout
                request.timeout = _requestTimeoutSeconds;

                // Send the request
                UnityWebRequestAsyncOperation operation = request.SendWebRequest();

                // Wait for the request to complete
                while (!operation.isDone)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        request.Abort();
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    await Task.Yield();
                }

                // No answer came back
                if (request.result == UnityWebRequest.Result.ConnectionError)
                {
                    return new ApiRawResponse
                    {
                        NoResponse = true,
                        NeverSent = ApiRequestRunner.IsCertainNothingWasSent(request.error),
                        Error = request.error
                    };
                }

                return new ApiRawResponse
                {
                    StatusCode = request.responseCode,
                    Body = request.downloadHandler != null ? request.downloadHandler.text : null,
                    RetryAfter = request.GetResponseHeader("Retry-After")
                };
            }
        }

        /// <summary>
        /// Creates a UnityWebRequest with the specified parameters.
        /// </summary>
        /// <param name="method">The HTTP method (GET, POST, PUT, DELETE).</param>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="jsonBody">The request body as JSON text, or null for no body.</param>
        /// <param name="headers">Every header to send: the sign-in header and the headers of this call.</param>
        /// <returns>A configured UnityWebRequest ready to be sent.</returns>
        private UnityWebRequest CreateRequest(string method, string path, string jsonBody, Dictionary<string, string> headers)
        {
            // Combine base URL and path
            string url = $"{_baseUrl.TrimEnd('/')}/{path.TrimStart('/')}";

            // Create request
            UnityWebRequest request = new UnityWebRequest(url, method);

            // Set up handlers
            request.downloadHandler = new DownloadHandlerBuffer();

            // Add body if needed (for POST and PUT)
            if (jsonBody != null)
            {
                byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.SetRequestHeader("Content-Type", "application/json");
            }

            if (headers != null)
            {
                foreach (var header in headers)
                {
                    request.SetRequestHeader(header.Key, header.Value);
                }
            }

            return request;
        }

        internal override Task WaitBeforeRetryAsync(int retryCount, CancellationToken cancellationToken)
        {
            return Wait(CalculateRetryDelay(retryCount), cancellationToken);
        }

        /// <summary>
        /// Calculates the delay before retrying a failed request.
        /// Uses exponential backoff with jitter.
        /// </summary>
        /// <param name="retryCount">The current retry attempt.</param>
        /// <returns>The time to wait before the next retry.</returns>
        // Task.Delay never finishes in WebGL builds (no threads, so its timer never fires).
        // Awaitable runs on Unity's player loop, which works on every platform.
        private static async Task Wait(TimeSpan delay, CancellationToken cancellationToken)
        {
            await Awaitable.WaitForSecondsAsync((float)delay.TotalSeconds, cancellationToken);
        }

        private TimeSpan CalculateRetryDelay(int retryCount)
        {
            // Exponential backoff: 2^retry * 100ms + random jitter
            int baseDelayMs = (int)Math.Pow(2, retryCount) * 100;
            int jitterMs = new System.Random().Next(0, 100);
            int delayMs = Math.Min(baseDelayMs + jitterMs, 10000); // Cap at 10 seconds
            return TimeSpan.FromMilliseconds(delayMs);
        }
    }
}