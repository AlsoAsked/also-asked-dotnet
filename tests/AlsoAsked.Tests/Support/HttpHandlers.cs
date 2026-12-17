using System.Net;
using System.Net.Http;

namespace AlsoAsked.Tests.Support;

/// <summary>The HTTP handlers the tests inject: <c>SocketsHttpHandler</c> where there is one, <c>HttpClientHandler</c> on .NET Framework.</summary>
internal static class HttpHandlers
{
    /// <summary>A handler that doesn't follow redirects, as the README's IHttpClientFactory snippet sets up.</summary>
    internal static HttpMessageHandler NoRedirect() =>
#if ALSOASKED_NET481
        new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
#else
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = System.TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.All,
        };
#endif

    /// <summary>A handler that decodes gzip and deflate bodies itself and doesn't follow redirects.</summary>
    internal static HttpMessageHandler Decompressing() =>
#if ALSOASKED_NET481
        new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = false,
        };
#else
        new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = false,
        };
#endif
}
