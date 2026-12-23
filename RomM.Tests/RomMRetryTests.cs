using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using RomM.Games;
using Xunit;

namespace RomM.Tests
{
    public class RomMRetryTests
    {
        private static readonly TimeSpan[] TwoRetries = { TimeSpan.Zero, TimeSpan.Zero };

        private int _calls;

        // Plays the outcomes in order; an exception is thrown, a status is returned.
        private Task<HttpResponseMessage> Send(CancellationToken ct, params object[] outcomes)
        {
            var queue = new Queue<object>(outcomes);
            return RomMRetry.SendAsync(_ =>
            {
                _calls++;
                var outcome = queue.Dequeue();
                if (outcome is Exception ex)
                    throw ex;
                return Task.FromResult(new HttpResponseMessage((HttpStatusCode)outcome));
            }, TwoRetries, ct);
        }

        [Fact]
        public async Task Success_is_returned_without_retrying()
        {
            Assert.Equal(HttpStatusCode.OK, (await Send(CancellationToken.None, HttpStatusCode.OK)).StatusCode);
            Assert.Equal(1, _calls);
        }

        [Fact]
        public async Task Timeout_and_server_error_are_retried()
        {
            var response = await Send(CancellationToken.None,
                new TaskCanceledException(), HttpStatusCode.GatewayTimeout, HttpStatusCode.OK);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(3, _calls);
        }

        [Fact]
        public async Task Repeated_timeouts_surface_as_a_request_failure()
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => Send(CancellationToken.None,
                new TaskCanceledException(), new TaskCanceledException(), new TaskCanceledException()));
            Assert.Equal(3, _calls);
        }

        [Fact]
        public async Task Repeated_server_errors_surface_as_a_request_failure()
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => Send(CancellationToken.None,
                HttpStatusCode.BadGateway, HttpStatusCode.BadGateway, HttpStatusCode.BadGateway));
            Assert.Equal(3, _calls);
        }

        [Fact]
        public async Task Rejected_request_is_not_retried()
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => Send(CancellationToken.None, HttpStatusCode.Forbidden));
            Assert.Equal(1, _calls);
        }

        [Fact]
        public async Task Cancelling_stops_without_retrying()
        {
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(cts.Token, new TaskCanceledException()));
            }
            Assert.Equal(1, _calls);
        }
    }
}
