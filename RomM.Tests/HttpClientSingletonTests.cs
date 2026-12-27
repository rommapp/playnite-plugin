using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace RomM.Tests
{
    public class HttpClientSingletonTests
    {
        private static readonly string Body = new string('a', 4096);

        [Fact]
        public async Task Instance_RequestsGzipAndDecompressesTheResponse()
        {
            using (var server = new GzipServer())
            using (var response = await server.Get(HttpClientSingleton.Instance))
            {
                Assert.Contains("gzip", server.AcceptEncoding);
                Assert.Equal(Body, await response.Content.ReadAsStringAsync());
            }
        }

        [Fact]
        public async Task Downloads_DoesNotRequestCompressionAndKeepsContentLength()
        {
            using (var server = new GzipServer())
            using (var response = await server.Get(HttpClientSingleton.Downloads))
            {
                Assert.True(string.IsNullOrEmpty(server.AcceptEncoding));
                Assert.Equal(Body.Length, response.Content.Headers.ContentLength);
                Assert.Equal(Body, await response.Content.ReadAsStringAsync());
            }
        }

        [Fact]
        public async Task ConfiguredCredentials_AreSentByBothClients()
        {
            foreach (var client in new[] { HttpClientSingleton.Instance, HttpClientSingleton.Downloads })
            {
                HttpClientSingleton.ConfigureBasicAuth("user", "pass");
                Assert.Equal("Basic dXNlcjpwYXNz", await SentAuthorization(client));

                HttpClientSingleton.ConfigureAPIAuth("token");
                Assert.Equal("Bearer token", await SentAuthorization(client));
            }
        }

        private static async Task<string> SentAuthorization(HttpClient client)
        {
            using (var server = new GzipServer())
            using (await server.Get(client))
            {
                return server.Authorization;
            }
        }

        // Answers one request, compressing the body only when the client asks, as RomM's nginx does.
        private sealed class GzipServer : IDisposable
        {
            private readonly HttpListener listener = new HttpListener();
            private readonly string url = $"http://localhost:{FreePort()}/";

            public string AcceptEncoding { get; private set; }
            public string Authorization { get; private set; }

            public GzipServer()
            {
                listener.Prefixes.Add(url);
                listener.Start();
            }

            public async Task<HttpResponseMessage> Get(HttpClient client)
            {
                var serving = Serve();
                var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                await serving;
                return response;
            }

            private async Task Serve()
            {
                var context = await listener.GetContextAsync();
                AcceptEncoding = context.Request.Headers["Accept-Encoding"];
                Authorization = context.Request.Headers["Authorization"];

                var bytes = Encoding.UTF8.GetBytes(Body);
                if (AcceptEncoding != null && AcceptEncoding.Contains("gzip"))
                {
                    bytes = Gzip(bytes);
                    context.Response.AddHeader("Content-Encoding", "gzip");
                }

                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                context.Response.Close();
            }

            private static byte[] Gzip(byte[] bytes)
            {
                using (var output = new MemoryStream())
                {
                    using (var gzip = new GZipStream(output, CompressionMode.Compress))
                        gzip.Write(bytes, 0, bytes.Length);
                    return output.ToArray();
                }
            }

            private static int FreePort()
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
                finally { probe.Stop(); }
            }

            public void Dispose() => listener.Close();
        }
    }
}
