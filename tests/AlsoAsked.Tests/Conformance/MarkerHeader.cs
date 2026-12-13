using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The <c>marker-header</c> injected client: the stack's client wrapped so each request carries a header the SDK never sets.</summary>
internal static class MarkerHeader
{
    internal const string Name = "X-Injected-Client";
    internal const string Value = "1";

    /// <summary>Builds the injected client for the socket pass.</summary>
    internal static HttpClient Client() =>
        new(new Handler { InnerHandler = new HttpClientHandler() });

    private sealed class Handler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            request.Headers.TryAddWithoutValidation(Name, Value);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>The in-process counterpart: the fake transport wrapped to add the same header.</summary>
    internal sealed class Transport : IAttemptTransport
    {
        private readonly IAttemptTransport inner;

        internal Transport(IAttemptTransport inner) => this.inner = inner;

        public Task<TransportResponse> SendAsync(
            TransportRequest request,
            double timeToHeaders,
            CancellationToken cancellationToken
        )
        {
            var headers = new List<KeyValuePair<string, string>>(request.Headers)
            {
                new(Name, Value),
            };
            return inner.SendAsync(
                new TransportRequest(request.Method, request.Uri, headers, request.Body),
                timeToHeaders,
                cancellationToken
            );
        }
    }
}
