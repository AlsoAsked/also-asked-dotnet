using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;
using static AlsoAsked.Tests.Support.ScriptedClient;

namespace AlsoAsked.Tests;

/// <summary>The per-call timeout and retry overrides validate and apply to the whole call.</summary>
public sealed class CallOverrideTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private static TimeSpan? RequestTimeout(string invalid) =>
        invalid switch
        {
            "requestTimeout-zero" => TimeSpan.Zero,
            "requestTimeout-negative" => TimeSpan.FromSeconds(-1),
            _ => null,
        };

    private static int? MaxRetries(string invalid) => invalid == "maxRetries-negative" ? -1 : null;

    private static TimeSpan? MaxRetryWait(string invalid) =>
        invalid == "maxRetryWait-negative" ? TimeSpan.FromSeconds(-1) : null;

    [Theory]
    [InlineData("requestTimeout-zero")]
    [InlineData("requestTimeout-negative")]
    [InlineData("maxRetries-negative")]
    [InlineData("maxRetryWait-negative")]
    public async Task InvalidPerCallOverridesThrowBeforeSending(string invalid)
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, """{"id":"acc_1"}""")
        );
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions { BaseUrl = new Uri(TestClients.BaseUrl), HttpClient = http }
        );
        var token = TestContext.Current.CancellationToken;
        var timeout = RequestTimeout(invalid);
        var retries = MaxRetries(invalid);
        var retryWait = MaxRetryWait(invalid);
        var calls = new List<Func<Task>>
        {
            () =>
                client.GetAccountAsync(
                    token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.ListSearchesAsync(
                    cancellationToken: token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.GetSearchAsync(
                    SearchId,
                    token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.DeleteSearchAsync(
                    SearchId,
                    token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.PerformSearchAsync(
                    ["broad beans"],
                    cancellationToken: token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.StartSearchAsync(
                    ["broad beans"],
                    cancellationToken: token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            () =>
                client.WaitForSearchAsync(
                    SearchId,
                    cancellationToken: token,
                    requestTimeout: timeout,
                    maxRetries: retries,
                    maxRetryWait: retryWait
                ),
            async () =>
            {
                await foreach (
                    var _ in client.IterateSearchesAsync(
                        cancellationToken: token,
                        requestTimeout: timeout,
                        maxRetries: retries,
                        maxRetryWait: retryWait
                    )
                ) { }
            },
        };

        foreach (var call in calls)
        {
            var error = await Assert.ThrowsAsync<InvalidArgumentException>(call);
            Assert.Equal(invalid.Split('-')[0], error.Argument);
        }

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PerCallMaxRetriesOverridesTheClientOption()
    {
        var calls = 0;
        using var handler = new StubHandler(_ =>
            ++calls == 1
                ? TestClients.Json(
                    HttpStatusCode.InternalServerError,
                    """{"status":"internal_server","message":"oops"}"""
                )
                : TestClients.Json(HttpStatusCode.OK, """{"id":"acc_1"}""")
        );
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(TestClients.BaseUrl),
                MaxRetries = 0,
                HttpClient = http,
            }
        );

        var account = await client.GetAccountAsync(
            TestContext.Current.CancellationToken,
            maxRetries: 1
        );

        Assert.Equal("acc_1", account.Id);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task PerCallMaxRetryWaitOverridesTheClientOption()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        var scripted = Create(
            List(
                Exchange("GET", "/account", 429, limited, headers: ",[\"Retry-After\",\"10\"]"),
                Exchange("GET", "/account", 200, """{"id":"acc_1"}""")
            ),
            options => options.MaxRetryWait = TimeSpan.Zero
        );

        var account = await scripted.Client.GetAccountAsync(
            TestContext.Current.CancellationToken,
            maxRetryWait: TimeSpan.FromSeconds(30)
        );

        Assert.Equal("acc_1", account.Id);
        Assert.Equal(2, scripted.Transport.Log.Count);
        Assert.True(scripted.Clock.Mono >= 10_000);
    }

    [Fact]
    public async Task PerCallRequestTimeoutLimitsTheAttempt()
    {
        var scripted = Create(
            List(Exchange("GET", "/account", 200, """{"id":"acc_1"}""", delayHeaders: 10)),
            options =>
            {
                options.RequestTimeout = TimeSpan.FromSeconds(30);
                options.MaxRetries = 0;
            }
        );

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            scripted.Client.GetAccountAsync(
                TestContext.Current.CancellationToken,
                requestTimeout: TimeSpan.FromSeconds(5)
            )
        );

        Assert.Equal(1, error.Attempts);
        Assert.Single(scripted.Transport.Log);
        Assert.True(scripted.Clock.Mono >= 5_000);
    }
}
