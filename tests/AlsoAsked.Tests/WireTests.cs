using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Behaviour the scenarios can't see, driven against the conformance mock server's real sockets.</summary>
public sealed class WireTests
{
    private const string SearchId = "9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba";

    public static TheoryData<string> GzipConfigurations() =>
        [
            "sdk-owned",
            "injected-default",
            "injected-automatic-decompression",
            "injected-factory-style",
        ];

    private static HttpClient? InjectedClient(string configuration) =>
        configuration switch
        {
            "sdk-owned" => null,
            "injected-default" => new HttpClient(),
            // The handler decodes the body and drops Content-Encoding, so the SDK must not decode it again.
            "injected-automatic-decompression" => new HttpClient(
                new SocketsHttpHandler
                {
                    AutomaticDecompression =
                        DecompressionMethods.GZip | DecompressionMethods.Deflate,
                    AllowAutoRedirect = false,
                }
            ),
            _ => new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            },
        };

    [Theory]
    [MemberData(nameof(GzipConfigurations))]
    public async Task AGzipBodyIsDecodedOnceWhoeverDecodesIt(string configuration)
    {
        var session = await MockSession.OpenAsync("wire/compressed-body", "gzip");
        using var http = InjectedClient(configuration);
        var options = session.Options();
        options.HttpClient = http;
        using var client = new AlsoAskedClient(MockSession.SandboxKey, options);

        var search = await client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken);

        Assert.Equal(SearchId, search.Id);
        Assert.True(search.IsComplete);
        await session.AssertPassedAsync();
    }

    [Fact]
    public async Task AnInjectedClientTimeoutEndsTheCallAtItsLimitNotAfterTheStacksDefault()
    {
        var session = await MockSession.OpenAsync(
            "wire/injected-client-timeouts",
            "dotnet-httpclient-timeout"
        );
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var options = session.Options();
        options.HttpClient = http;
        using var client = new AlsoAskedClient(MockSession.SandboxKey, options);
        var watch = Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        watch.Stop();
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 5);
        Assert.True(error.Retryable);
        Assert.Equal(1, error.Attempts);
        await session.AssertPassedAsync();
    }
}
