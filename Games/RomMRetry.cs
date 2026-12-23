using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RomM.Games
{
    // Retries a request to the RomM server when the failure is one that may pass on its own.
    internal static class RomMRetry
    {
        // One wait per retry, so a request is attempted one more time than there are entries.
        public static readonly TimeSpan[] DefaultDelays = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5) };

        /// <summary>
        /// The first successful response. Throws <see cref="HttpRequestException"/> once the attempts
        /// run out or the server rejects the request outright, and
        /// <see cref="OperationCanceledException"/> only when <paramref name="ct"/> was cancelled.
        /// </summary>
        public static async Task<HttpResponseMessage> SendAsync(
            Func<CancellationToken, Task<HttpResponseMessage>> send, TimeSpan[] delays, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                HttpResponseMessage response = null;
                HttpRequestException failure = null;
                try
                {
                    response = await send(ct).ConfigureAwait(false);
                }
                // HttpClient reports its own timeout as a cancellation, so only the token tells a
                // slow server apart from a user who pressed cancel.
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    failure = new HttpRequestException("The request timed out.", ex);
                }
                catch (HttpRequestException ex)
                {
                    failure = ex;
                }

                if (response?.IsSuccessStatusCode == true)
                    return response;

                if (attempt >= delays.Length || (response != null && !IsTransient(response.StatusCode)))
                {
                    if (failure != null)
                        throw failure;

                    using (response)
                        response.EnsureSuccessStatusCode();
                }

                response?.Dispose();
                await Task.Delay(delays[attempt], ct).ConfigureAwait(false);
            }
        }

        private static bool IsTransient(HttpStatusCode status)
            => (int)status >= 500 || status == HttpStatusCode.RequestTimeout || (int)status == 429;
    }
}
