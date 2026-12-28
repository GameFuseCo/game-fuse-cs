using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GameFuse.Exceptions;

namespace GameFuse.Transport
{
    /// <summary>
    /// What one try of a request gave back, before anything is read from it.
    /// </summary>
    internal struct ApiRawResponse
    {
        /// <summary>True when no answer came back at all (offline, timed out, connection dropped).</summary>
        public bool NoResponse;

        /// <summary>
        /// With NoResponse: true when it is certain the request never reached the server
        /// (the server's name could not be found, or no connection could be made).
        /// </summary>
        public bool NeverSent;

        /// <summary>With NoResponse: the error text of the HTTP layer.</summary>
        public string Error;

        /// <summary>The HTTP status code of the answer.</summary>
        public long StatusCode;

        /// <summary>The body of the answer as text.</summary>
        public string Body;

        /// <summary>The Retry-After header of the answer, or null when it had none.</summary>
        public string RetryAfter;
    }

    /// <summary>
    /// Sends one API request and decides whether it may be sent again. No Unity types here, so
    /// the rules are tested outside Unity (Tests~/GameFuse.Multiplayer.Tests/TransportTests.cs).
    ///
    /// The rules:
    /// - An answer that came back and could not be read is never a reason to send the request again.
    /// - GET is sent again when no answer came back, or the answer was 408 or 5xx.
    /// - Everything else (POST, PUT, PATCH, DELETE) changes something on the server, so it is sent
    ///   again only when it is certain the request never reached the server.
    /// - With maxRetryAttempts 0 nothing is sent again (ApiRequestOptions.NoRetry asks for that).
    /// </summary>
    internal static class ApiRequestRunner
    {
        /// <summary>
        /// Runs the request.
        /// </summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="sendOnce">Sends the request one time and gives back what came.</param>
        /// <param name="waitBeforeRetry">Waits before try number N + 1 (it is given N, starting at 1).</param>
        /// <param name="maxRetryAttempts">How many times the request may be sent again.</param>
        /// <param name="read">Turns the body of a 2xx answer into the result. Null reads it as JSON.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        public static async Task<TResponse> RunAsync<TResponse>(
            string method,
            Func<Task<ApiRawResponse>> sendOnce,
            Func<int, Task> waitBeforeRetry,
            int maxRetryAttempts,
            Func<string, TResponse> read = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            bool mayRepeat = MayRepeatAfterAnAnswerOrSilence(method);
            int retryCount = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ApiRawResponse response;
                try
                {
                    response = await sendOnce();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (GameFuseApiException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // The request could not be built or handed to the HTTP layer. Trying again gives the same.
                    throw new GameFuseApiException($"The request could not be sent: {ex.Message}", ex);
                }

                if (response.NoResponse)
                {
                    if ((mayRepeat || response.NeverSent) && retryCount < maxRetryAttempts)
                    {
                        retryCount++;
                        await waitBeforeRetry(retryCount);
                        continue;
                    }
                    throw new GameFuseApiException($"Network error: {response.Error}", HttpStatusCode.ServiceUnavailable);
                }

                HttpStatusCode statusCode = (HttpStatusCode)response.StatusCode;

                if (!HttpResponseHandler.IsSuccessStatusCode(statusCode))
                {
                    if (mayRepeat && retryCount < maxRetryAttempts && HttpResponseHandler.ShouldRetry(statusCode))
                    {
                        retryCount++;
                        await waitBeforeRetry(retryCount);
                        continue;
                    }
                    throw ApiErrorReader.ToException(statusCode, response.Body, response.RetryAfter);
                }

                // The server did what was asked. Whatever goes wrong from here on, the request is not sent again.
                try
                {
                    return read != null ? read(response.Body) : GameFuseJson.Read<TResponse>(response.Body);
                }
                catch (Exception ex)
                {
                    throw new GameFuseApiException(
                        $"GameFuse answered {(int)statusCode} and did what was asked, but the answer could not be read: {ex.Message}",
                        statusCode,
                        ex)
                    {
                        ResponseBody = response.Body
                    };
                }
            }
        }

        /// <summary>
        /// True for the methods that only read (GET, HEAD): sending them twice changes nothing.
        /// </summary>
        public static bool MayRepeatAfterAnAnswerOrSilence(string method)
        {
            return string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when the HTTP layer's error text says the request never left: the server's name
        /// could not be found, or no connection could be made. A timeout or a dropped connection is
        /// not certain, because the server may already have done the work.
        /// </summary>
        public static bool IsCertainNothingWasSent(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            string text = error.ToLowerInvariant();
            return text.Contains("cannot resolve") || text.Contains("cannot connect") || text.Contains("could not resolve") || text.Contains("couldn't connect");
        }
    }
}
