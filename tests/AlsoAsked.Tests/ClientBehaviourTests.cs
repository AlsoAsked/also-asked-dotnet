using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Http;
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
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            client.GetAccountAsync(cancellationToken: TestContext.Current.CancellationToken)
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
        var client = TestClients.Create(handler);

        await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            client.GetAccountAsync(cancellationToken: TestContext.Current.CancellationToken)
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
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetAccountAsync(cancellationToken: source.Token)
        );

        Assert.IsNotType<ApiTimeoutException>(error);
    }

    [Fact]
    public async Task AnInjectedClientTimeoutBelowTheServerWaitMakesASearchAsync()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
        );
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(30),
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

        await client.PerformSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Contains("\"async\":true", handler.Requests[0].Body, StringComparison.Ordinal);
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
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetAccountAsync(cancellationToken: TestContext.Current.CancellationToken)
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
        var client = TestClients.Create(handler);

        await client.PerformSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );
        await client.GetSearchAsync(
            SearchId,
            cancellationToken: TestContext.Current.CancellationToken
        );

        var post = handler.Requests[0];
        var get = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal("application/json", post.ContentType);
        Assert.Contains("broad beans", post.Body, StringComparison.Ordinal);
        Assert.Equal(TestClients.ApiKey, post.Headers["X-Api-Key"]);
        Assert.Equal("application/json", post.Headers["Accept"]);
        Assert.False(post.Headers.ContainsKey("Accept-Encoding"));
        Assert.True(post.Headers.ContainsKey("Idempotency-Key"));
        Assert.Null(get.ContentType);
        Assert.False(get.Headers.ContainsKey("Idempotency-Key"));
        Assert.Equal(string.Empty, get.Body);
    }

    [Fact]
    public async Task ABodyWithAnEncodingLeftByTheStackIsAnUnexpectedResponseAndAPlainOneIsLeftAlone()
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
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        var plain = await client.GetSearchAsync(
            "plainbody",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Contains("gzip", error.Message, StringComparison.Ordinal);
        Assert.Equal(SearchId, plain.Id);
    }

    [Fact]
    public async Task AReadFailureDuringDecompressionIsAConnectionError()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new InvalidDataContent(),
        });
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact]
    public async Task AnEmptyBodyWithAGzipHeaderIsEmpty()
    {
        using var handler = new StubHandler(_ =>
            TestClients.Bytes(HttpStatusCode.NoContent, [], "gzip")
        );
        var client = TestClients.Create(handler);

        var meta = await client.DeleteSearchAsync(
            SearchId,
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.False(meta.Replayed);
    }

    [Fact]
    public async Task AContentStreamThatFailsDisposesTheResponseAndRethrows()
    {
        var content = new ThrowingContent();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content,
        });
        using var http = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var transport = new HttpClientTransport(http);
        var request = new TransportRequest(
            HttpMethod.Get,
            new Uri(TestClients.BaseUrl + "/account"),
            [],
            null
        );

        var error = await Assert.ThrowsAsync<IOException>(() =>
            transport.SendAsync(request, 30_000, TestContext.Current.CancellationToken)
        );

        Assert.Contains("content stream", error.Message, StringComparison.Ordinal);
        Assert.True(content.Disposed);
    }

    private sealed class ThrowingContent : HttpContent
    {
        internal bool Disposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.CompletedTask;

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromException<Stream>(new IOException("The content stream could not be read."));

#if !ALSOASKED_NET481
        protected override Task<Stream> CreateContentReadStreamAsync(
            CancellationToken cancellationToken
        ) => Task.FromException<Stream>(new IOException("The content stream could not be read."));
#endif

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class InvalidDataContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.CompletedTask;

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new InvalidDataStream());

#if !ALSOASKED_NET481
        protected override Task<Stream> CreateContentReadStreamAsync(
            CancellationToken cancellationToken
        ) => Task.FromResult<Stream>(new InvalidDataStream());
#endif

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return true;
        }
    }

    private sealed class InvalidDataStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new InvalidDataException("The decompressed body is corrupt.");

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        ) => Task.FromException<int>(new InvalidDataException("The decompressed body is corrupt."));

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
