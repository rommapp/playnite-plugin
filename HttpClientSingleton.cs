using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace RomM
{
    public static class HttpClientSingleton
    {
        private static readonly HttpClient httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        });

        // ROM downloads never ask for compression: automatic decompression strips Content-Length
        // from a compressed response, and the download queue needs it to show progress.
        private static readonly HttpClient downloadClient = new HttpClient();

        static HttpClientSingleton()
        {
            foreach (var client in new[] { httpClient, downloadClient })
            {
                client.DefaultRequestHeaders.Accept.Clear();
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            }
        }

        public static void ConfigureBasicAuth(string username, string password)
        {
            var base64Credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{username}:{password}"));
            SetAuthorization(new AuthenticationHeaderValue("Basic", base64Credentials));
        }
        public static void ConfigureAPIAuth(string apiToken)
        {
            SetAuthorization(new AuthenticationHeaderValue("Bearer", apiToken));
        }

        private static void SetAuthorization(AuthenticationHeaderValue authorization)
        {
            httpClient.DefaultRequestHeaders.Authorization = authorization;
            downloadClient.DefaultRequestHeaders.Authorization = authorization;
        }

        public static HttpClient Instance => httpClient;

        public static HttpClient Downloads => downloadClient;
    }
}
