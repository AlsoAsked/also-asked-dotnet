using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Request and response handling that the scenarios can't see, over a stub HTTP handler.</summary>
public sealed class ClientBehaviourTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    [Fact]
    public async Task ATaskCanceledExceptionWithAnInnerTimeoutExceptionIsAnApiTimeout()
    {
        using var handler = new StubHandler(
            (_, _) =>
                throw new TaskCanceledException("The request timed out.", new TimeoutException())
        );
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.True(error.Retryable);
        Assert.Equal(1, error.Attempts);
    }

    [Fact]
    public async Task APlainTaskCanceledExceptionFromTheInjectedClientTimeoutIsAnApiTimeout()
    {
        using var handler = new StubHandler(
            (_, _) => throw new TaskCanceledException("HttpClient.Timeout elapsed.")
        );
        using var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ACallersCancellationIsNotATimeout()
    {
        using var source = new CancellationTokenSource();
        using var handler = new StubHandler(
            (_, token) =>
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new HttpResponseMessage());
            }
        );
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAccountAsync(source.Token)
        );

        Assert.IsNotType<ApiTimeoutException>(error);
    }

    [Fact]
    public async Task AFailureBeforeAnyResponseIsAConnectionErrorWithItsCause()
    {
        using var handler = new StubHandler(
            (_, _) =>
                throw new HttpRequestException(
                    "Connection refused.",
                    new IOException("reset by peer")
                )
        );
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.IsType<HttpRequestException>(error.InnerException);
        Assert.IsType<IOException>(error.InnerException!.InnerException);
    }

    [Fact]
    public async Task APostCarriesItsContentTypeAndAGetDoesNot()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
        );
        using var client = TestClients.Create(handler);

        await client.PerformSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );
        await client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken);

        var post = handler.Requests[0];
        var get = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal("application/json", post.ContentType);
        Assert.Contains("broad beans", post.Body, StringComparison.Ordinal);
        Assert.Equal(TestClients.ApiKey, post.Headers["X-Api-Key"]);
        Assert.Equal("application/json", post.Headers["Accept"]);
        Assert.Equal("gzip", post.Headers["Accept-Encoding"]);
        Assert.True(post.Headers.ContainsKey("Idempotency-Key"));
        Assert.Null(get.ContentType);
        Assert.False(get.Headers.ContainsKey("Idempotency-Key"));
        Assert.Equal(string.Empty, get.Body);
    }

    [Fact]
    public async Task AGzipBodyWithItsHeaderIsDecodedAndAPlainOneIsLeftAlone()
    {
        using var handler = new StubHandler(request =>
            request.Uri.AbsolutePath.EndsWith("/plainbody", StringComparison.Ordinal)
                ? TestClients.Bytes(
                    HttpStatusCode.OK,
                    System.Text.Encoding.UTF8.GetBytes(TestClients.SearchJson),
                    null
                )
                : TestClients.Bytes(
                    HttpStatusCode.OK,
                    TestClients.Gzip(TestClients.SearchJson),
                    "gzip"
                )
        );
        using var client = TestClients.Create(handler);

        var gzipped = await client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken);
        var plain = await client.GetSearchAsync("plainbody", TestContext.Current.CancellationToken);

        Assert.Equal(SearchId, gzipped.Id);
        Assert.Equal(SearchId, plain.Id);
    }

    [Fact]
    public async Task AGzipBodyWithABadTrailerIsAConnectionError()
    {
        var body = TestClients.Gzip(TestClients.SearchJson);
        body[body.Length - 6] ^= 0xFF;
        using var handler = new StubHandler(_ =>
            TestClients.Bytes(HttpStatusCode.OK, body, "gzip")
        );
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact]
    public async Task AnEmptyBodyWithAGzipHeaderIsEmpty()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Bytes(HttpStatusCode.NoContent, [], "gzip")
        );
        using var client = TestClients.Create(handler);

        var meta = await client.DeleteSearchAsync(SearchId, TestContext.Current.CancellationToken);

        Assert.False(meta.Replayed);
    }
}
