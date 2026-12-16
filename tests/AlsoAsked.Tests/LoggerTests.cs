using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The optional client logger receives safe diagnostics for attempts, retries and responses.</summary>
public sealed class LoggerTests
{
    [Fact]
    public async Task LoggerReceivesAttemptRetryAndResponseWithoutTheApiKey()
    {
        var lines = new List<string>();
        var calls = 0;
        using var handler = new StubHandler(_ =>
            ++calls == 1
                ? TestClients.Json(
                    HttpStatusCode.InternalServerError,
                    "{\"message\":\"" + TestClients.ApiKey + "\"}"
                )
                : TestClients.Json(HttpStatusCode.OK, """{"id":"acc_1"}""")
        );
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(TestClients.BaseUrl),
                MaxRetries = 1,
                HttpClient = http,
                Logger = lines.Add,
            }
        );

        var account = await client.GetAccountAsync(TestContext.Current.CancellationToken);

        Assert.Equal("acc_1", account.Id);
        Assert.Contains(lines, line =>
            line.Contains("GET /account attempt 1", StringComparison.Ordinal)
            && line.Contains("timeout", StringComparison.Ordinal)
        );
        Assert.Contains(lines, line =>
            line.Contains("GET /account attempt 1 -> 500", StringComparison.Ordinal)
        );
        Assert.Contains(lines, line =>
            line.Contains("GET /account attempt 1 retrying in", StringComparison.Ordinal)
            && line.Contains("status 500", StringComparison.Ordinal)
        );
        Assert.Contains(lines, line =>
            line.Contains("GET /account attempt 2 -> 200", StringComparison.Ordinal)
        );
        Assert.All(lines, line =>
            Assert.DoesNotContain(TestClients.ApiKey, line, StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task LoggerExceptionsAreNotCaught()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, """{"id":"acc_1"}""")
        );
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(TestClients.BaseUrl),
                HttpClient = http,
                Logger = _ => throw new InvalidOperationException("logger failed"),
            }
        );

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("logger failed", error.Message);
    }
}
