using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The optional client logger receives debug-level safe diagnostics for attempts, retries and responses.</summary>
public sealed class LoggerTests
{
    private sealed class RecordingLogger : ILogger
    {
        internal List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class ThrowingLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => throw new InvalidOperationException("logger failed");

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => throw new InvalidOperationException("logger failed");
    }

    [Fact]
    public async Task LoggerReceivesDebugAttemptRetryAndResponseWithoutTheApiKeyOrBody()
    {
        var logger = new RecordingLogger();
        var calls = 0;
        using var handler = new StubHandler(_ =>
            ++calls == 1
                ? TestClients.Json(
                    HttpStatusCode.InternalServerError,
                    "{\"message\":\"" + TestClients.ApiKey + "\",\"secret\":\"body-text\"}"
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
                Logger = logger,
            }
        );

        var account = await client.GetAccountAsync(
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal("acc_1", account.Id);
        Assert.All(logger.Entries, entry => Assert.Equal(LogLevel.Debug, entry.Level));
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("GET /account attempt 1", StringComparison.Ordinal)
            && entry.Message.Contains("timeout", StringComparison.Ordinal)
        );
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("GET /account attempt 1 -> 500", StringComparison.Ordinal)
        );
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("GET /account attempt 1 retrying in", StringComparison.Ordinal)
            && entry.Message.Contains("status 500", StringComparison.Ordinal)
        );
        Assert.Contains(logger.Entries, entry =>
            entry.Message.Contains("GET /account attempt 2 -> 200", StringComparison.Ordinal)
        );
        Assert.All(logger.Entries, entry =>
        {
            Assert.DoesNotContain(TestClients.ApiKey, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("body-text", entry.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AThrowingLoggerDoesNotLoseACreatedSearch()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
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
                MaxRetries = 0,
                HttpClient = http,
                Logger = new ThrowingLogger(),
            }
        );

        var search = await client.PerformSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal("k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg", search.Id);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AThrowingLoggerDoesNotChangeAnErrorOutcome()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(
                HttpStatusCode.InternalServerError,
                """{"status":"internal_server","message":"oops"}"""
            )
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
                MaxRetries = 0,
                HttpClient = http,
                Logger = new ThrowingLogger(),
            }
        );

        var error = await Assert.ThrowsAsync<ServerException>(() =>
            client.GetAccountAsync(cancellationToken: TestContext.Current.CancellationToken)
        );

        Assert.Equal(500, error.StatusCode);
    }
}
