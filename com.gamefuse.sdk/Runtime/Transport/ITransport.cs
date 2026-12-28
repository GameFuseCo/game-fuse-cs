using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse.Transport
{
    /// <summary>
    /// Interface for the HTTP transport layer used by GameFuse SDK.
    /// </summary>
    public interface ITransport
    {
        /// <summary>
        /// Executes a GET request to the specified path.
        /// </summary>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> GetAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a POST request to the specified path with the provided body.
        /// </summary>
        /// <typeparam name="TRequest">The request body type.</typeparam>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> PostAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a POST request to the specified path with the provided body, expecting no response body.
        /// </summary>
        /// <typeparam name="TRequest">The request body type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        Task PostAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a PUT request to the specified path with the provided body.
        /// </summary>
        /// <typeparam name="TRequest">The request body type.</typeparam>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> PutAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a PUT request to the specified path with the provided body, expecting no response body.
        /// </summary>
        /// <typeparam name="TRequest">The request body type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        Task PutAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a DELETE request to the specified path.
        /// </summary>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> DeleteAsync<TResponse>(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a DELETE request to the specified path with the provided body.
        /// </summary>
        /// <typeparam name="TRequest">The request body type.</typeparam>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> DeleteAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);


        Task<TResponse> PatchAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);
        Task PatchAsync<TRequest>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a DELETE request to the specified path, expecting no response body.
        /// </summary>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        Task DeleteAsync(string path, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sets a function that will be called to add authentication headers to requests.
        /// </summary>
        /// <param name="authHeaderProvider">A function that returns the authentication headers.</param>
        void SetAuthHeaderProvider(Func<Dictionary<string, string>> authHeaderProvider);
    }

    /// <summary>
    /// How one request is sent, when it differs from the transport's usual rules.
    /// </summary>
    public class ApiRequestOptions
    {
        /// <summary>
        /// True to send the request one time only: it is not sent again after a 5xx answer, after no
        /// answer, or when it could not be sent. Used for calls where GameFuse itself asks another
        /// service (Steam) and says in the answer how long to wait.
        /// </summary>
        public bool NoRetry { get; set; }
    }

    /// <summary>
    /// A transport that takes ApiRequestOptions for one request. UnityWebRequestTransport is one.
    /// A transport that is only an ITransport still works: the options are then left out.
    /// </summary>
    public interface ITransportWithOptions : ITransport
    {
        /// <summary>
        /// Executes a request with the given options.
        /// </summary>
        /// <typeparam name="TResponse">The expected response type.</typeparam>
        /// <param name="method">The HTTP method ("GET", "POST", ...).</param>
        /// <param name="path">The API endpoint path (relative to the base URL).</param>
        /// <param name="body">The request body object to be serialized, or null for no body.</param>
        /// <param name="options">How to send this request. Null means the usual rules.</param>
        /// <param name="headers">Optional headers to include in the request.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the request.</param>
        /// <returns>A task representing the asynchronous operation, containing the deserialized response.</returns>
        Task<TResponse> SendAsync<TResponse>(string method, string path, object body, ApiRequestOptions options, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Sends a request one time only on any ITransport.
    /// </summary>
    internal static class TransportOnce
    {
        private static readonly ApiRequestOptions NoRetry = new ApiRequestOptions { NoRetry = true };

        /// <summary>GET that is not sent again, whatever comes back.</summary>
        public static Task<TResponse> GetOnceAsync<TResponse>(ITransport transport, string path, CancellationToken cancellationToken)
        {
            var withOptions = transport as ITransportWithOptions;
            if (withOptions != null) return withOptions.SendAsync<TResponse>("GET", path, null, NoRetry, null, cancellationToken);
            return transport.GetAsync<TResponse>(path, null, cancellationToken);
        }

        /// <summary>POST that is not sent again, whatever comes back.</summary>
        public static Task<TResponse> PostOnceAsync<TRequest, TResponse>(ITransport transport, string path, TRequest body, CancellationToken cancellationToken)
        {
            var withOptions = transport as ITransportWithOptions;
            if (withOptions != null) return withOptions.SendAsync<TResponse>("POST", path, body, NoRetry, null, cancellationToken);
            return transport.PostAsync<TRequest, TResponse>(path, body, null, cancellationToken);
        }
    }
}
