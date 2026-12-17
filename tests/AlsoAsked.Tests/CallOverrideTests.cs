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

    private static RequestOptions Options(string invalid) =>
        invalid switch
        {
            "RequestTimeout-zero" => new RequestOptions { RequestTimeout = TimeSpan.Zero },
            "RequestTimeout-negative" => new RequestOptions
            {
                RequestTimeout = TimeSpan.FromSeconds(-1),
            },
            "MaxRetries-negative" => new RequestOptions { MaxRetries = -1 },
            "MaxRetryWait-negative" => new RequestOptions
            {
                MaxRetryWait = TimeSpan.FromSeconds(-1),
            },
            _ => new RequestOptions(),
        };

    [Theory]
    [InlineData("RequestTimeout-zero")]
    [InlineData("RequestTimeout-negative")]
    [InlineData("MaxRetries-negative")]
    [InlineData("MaxRetryWait-negative")]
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
        var options = Options(invalid);
        var calls = new List<Func<Task>>
        {
            () => client.GetAccountAsync(options, token),
            () => client.ListSearchesAsync(cancellationToken: token, requestOptions: options),
            () => client.GetSearchAsync(SearchId, options, token),
            () => client.DeleteSearchAsync(SearchId, options, token),
            () =>
                client.PerformSearchAsync(
                    ["broad beans"],
                    requestOptions: options,
                    cancellationToken: token
                ),
            () =>
                client.StartSearchAsync(
                    ["broad beans"],
                    requestOptions: options,
                    cancellationToken: token
                ),
            () => client.WaitForSearchAsync(SearchId, options, token),
            async () =>
            {
                await foreach (
                    var _ in client.IterateSearchesAsync(
                        cancellationToken: token,
                        requestOptions: options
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
    public async Task WaitTimeoutIsRejectedWhereItIsNotSupported()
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
        var wait = new RequestOptions { WaitTimeout = TimeSpan.FromSeconds(1) };
        var calls = new List<Func<Task>>
        {
            () => client.GetAccountAsync(wait, token),
            () => client.ListSearchesAsync(requestOptions: wait, cancellationToken: token),
            () => client.GetSearchAsync(SearchId, wait, token),
            () => client.DeleteSearchAsync(SearchId, wait, token),
            () =>
                client.StartSearchAsync(
                    ["broad beans"],
                    requestOptions: wait,
                    cancellationToken: token
                ),
            async () =>
            {
                await foreach (
                    var _ in client.IterateSearchesAsync(
                        requestOptions: wait,
                        cancellationToken: token
                    )
                ) { }
            },
        };

        foreach (var call in calls)
        {
            var error = await Assert.ThrowsAsync<InvalidArgumentException>(call);
            Assert.Equal("WaitTimeout", error.Argument);
        }

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task AWrongSignWaitTimeoutThrowsBeforeSending()
    {
        var scripted = Create(List());
        var error = await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                requestOptions: new RequestOptions { WaitTimeout = TimeSpan.FromSeconds(-1) },
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("WaitTimeout", error.Argument);
        Assert.Empty(scripted.Transport.Log);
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
            new RequestOptions { MaxRetries = 1 },
            TestContext.Current.CancellationToken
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
            new RequestOptions { MaxRetryWait = TimeSpan.FromSeconds(30) },
            TestContext.Current.CancellationToken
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
                new RequestOptions { RequestTimeout = TimeSpan.FromSeconds(5) },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(1, error.Attempts);
        Assert.Single(scripted.Transport.Log);
        Assert.True(scripted.Clock.Mono >= 5_000);
    }
}
