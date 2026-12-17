using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Requests;

namespace AlsoAsked.Internal.Http;

/// <summary>What one attempt produced.</summary>
internal enum SentKind
{
    /// <summary>A whole response.</summary>
    Whole,

    /// <summary>The headers of a response whose body failed to arrive.</summary>
    Partial,

    /// <summary>No response.</summary>
    None,
}

/// <summary>The result of one attempt: a whole response, a partial one or nothing.</summary>
internal sealed class Sent
{
    internal SentKind Kind { get; init; } = default!;

    internal DateTimeOffset SentAt { get; init; } = default!;

    /// <summary>Gets the attempt's timeout, in milliseconds.</summary>
    internal double Timeout { get; init; } = default!;

    internal Reply? Reply { get; init; }

    internal Exception? Error { get; init; }

    /// <summary>Gets a value indicating whether the attempt's own timer ended it.</summary>
    internal bool TimedOut { get; init; }
}

/// <summary>Sends one attempt of a request and reads its whole body, under the attempt's own limits.</summary>
internal sealed class Attempts
{
    private readonly ClientConfig config;
    private readonly Seams seams;
    private readonly IAttemptTransport transport;

    internal Attempts(ClientConfig config, Seams seams, IAttemptTransport transport)
    {
        this.config = config;
        this.seams = seams;
        this.transport = transport;
    }

    /// <summary>
    /// Sends the next attempt of an exchange. It throws only when the caller's own token cancelled the call.
    /// </summary>
    internal async Task<Sent> SendAsync(Exchange exchange)
    {
        var spec = exchange.Spec;
        var (body, timeout) = Prepare(exchange);
        var sentAt = seams.Time.GetUtcNow();
        Diagnostics.Attempt(config.Logger, spec, exchange.AttemptNumber, timeout);
        var request = new TransportRequest(
            new HttpMethod(spec.Method),
            new Uri(config.BaseUrl + spec.Path + spec.Query, UriKind.Absolute),
            BuildHeaders(exchange, body is not null),
            body
        );
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(spec.CancellationToken);
        attempt.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(timeout, int.MaxValue - 1d)));
        TransportResponse response;
        try
        {
            response = await transport
                .SendAsync(request, timeout, attempt.Token)
                .ConfigureAwait(false);
        }
        catch (Exception error)
            when (error is not OperationCanceledException
                || !spec.CancellationToken.IsCancellationRequested
            )
        {
            return Failure(
                SentKind.None,
                sentAt,
                timeout,
                AsTimeout(error),
                null,
                spec.CancellationToken
            );
        }

        return await ReadResponseAsync(
                exchange,
                request.Uri,
                response,
                sentAt,
                timeout,
                attempt.Token
            )
            .ConfigureAwait(false);
    }

    private async Task<Sent> ReadResponseAsync(
        Exchange exchange,
        Uri sent,
        TransportResponse response,
        DateTimeOffset sentAt,
        double timeout,
        CancellationToken attemptToken
    )
    {
        var spec = exchange.Spec;
        using (response)
        {
            var headers = response.Headers;
            if (response.FinalUri is { } final)
            {
                return RedirectedTo(sent, final, headers, sentAt, timeout);
            }

            try
            {
                var bytes = await ReadBodyAsync(exchange, response, attemptToken)
                    .ConfigureAwait(false);
                return Whole(response.Status, headers, bytes, sentAt, timeout);
            }
            catch (Exception error)
                when (error is not OperationCanceledException
                    || !spec.CancellationToken.IsCancellationRequested
                )
            {
                var partial = new Reply(response.Status, headers, [], seams.Time.GetUtcNow());
                return Failure(
                    SentKind.Partial,
                    sentAt,
                    timeout,
                    AsTimeout(error),
                    partial,
                    spec.CancellationToken
                );
            }
        }
    }

    // An injected client followed a redirect: the answer came from another host, so it counts as the redirect it was
    // (a 302 with the final URL as its Location), never as the API's own response.
    private Sent RedirectedTo(
        Uri sent,
        Uri final,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        DateTimeOffset sentAt,
        double timeout
    )
    {
        var redirect = new List<KeyValuePair<string, string>>(headers)
        {
            new("Location", final.AbsoluteUri),
        };
        var otherHost = !string.Equals(sent.Host, final.Host, StringComparison.OrdinalIgnoreCase);
        return new Sent
        {
            Kind = SentKind.Whole,
            SentAt = sentAt,
            Timeout = timeout,
            Reply = new Reply(302, redirect, [], seams.Time.GetUtcNow())
            {
                // Another path or port on the same host sent the key nowhere new, so it isn't the other-host case.
                FollowedFrom = otherHost ? sent.Host : null,
                FollowedTo = otherHost ? final.Host : null,
            },
        };
    }

    private static Sent Failure(
        SentKind kind,
        DateTimeOffset sentAt,
        double timeout,
        Exception error,
        Reply? reply,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new Sent
        {
            Kind = kind,
            SentAt = sentAt,
            Timeout = timeout,
            Reply = reply,
            Error = error,
            TimedOut = IsTimeout(error),
        };
    }

    private static bool IsTimeout(Exception error) =>
        error is TimeoutException
        || (error is OperationCanceledException { InnerException: TimeoutException });

    private static Exception AsTimeout(Exception error) =>
        error is OperationCanceledException
            ? new TimeoutException("The request timed out.", error)
            : error;

    private Sent Whole(
        int status,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        byte[] body,
        DateTimeOffset sentAt,
        double timeout
    ) =>
        new()
        {
            Kind = SentKind.Whole,
            SentAt = sentAt,
            Timeout = timeout,
            Reply = new Reply(status, headers, body, seams.Time.GetUtcNow()),
        };

    /// <summary>
    /// Returns the wait bound of this attempt: none for <c>waitForSearch</c>'s first attempt, whose time to headers is
    /// the request timeout and whose body read the wait timeout doesn't cut.
    /// </summary>
    private static Bound? AttemptBound(Exchange exchange) =>
        exchange.Spec.FirstAttemptAtOnce && exchange.AttemptNumber == 1
            ? null
            : exchange.Spec.WaitBound;

    /// <summary>Returns the body to send and the per-attempt timeout: shortened to the wait bound and, for an async POST, to the default.</summary>
    private (byte[]? Body, double Timeout) Prepare(Exchange exchange)
    {
        var spec = exchange.Spec;
        var remaining = AttemptBound(exchange)?.Remaining();
        var timeout = Math.Max(
            1,
            remaining is null ? spec.RequestTimeout : Math.Min(spec.RequestTimeout, remaining.Value)
        );
        var stackTimeout = config.HttpClient?.Timeout;
        if (stackTimeout is { } limit && limit != Timeout.InfiniteTimeSpan)
        {
            timeout = Math.Max(1, Math.Min(timeout, limit.TotalMilliseconds));
        }

        if (!exchange.IsPost || spec.Search is null)
        {
            return (spec.Body?.Invoke(false), timeout);
        }

        var asynchronous = spec.Search.WantsAsync(timeout);
        if (asynchronous && spec.TimeoutIsDefault)
        {
            timeout = Math.Min(timeout, Defaults.RequestTimeoutOther);
        }

        return (spec.Body?.Invoke(asynchronous), timeout);
    }

    private List<KeyValuePair<string, string>> BuildHeaders(Exchange exchange, bool hasBody)
    {
        var headers = new List<KeyValuePair<string, string>>
        {
            new("Accept", "application/json"),
            new("User-Agent", config.UserAgent),
            new("X-Api-Key", config.ApiKey),
        };
        if (hasBody)
        {
            headers.Add(new("Content-Type", "application/json"));
        }

        var key = exchange.Spec.IdempotencyKeyHeader;
        if (key is not null)
        {
            headers.Add(new("Idempotency-Key", key));
        }

        return headers;
    }

    private async Task<byte[]> ReadBodyAsync(
        Exchange exchange,
        TransportResponse response,
        CancellationToken attemptToken
    )
    {
        var spec = exchange.Spec;
        using var stream = new InactivityStream(response.Body, seams, attemptToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        while (true)
        {
            var read = await stream
                .ReadAsync(chunk, 0, chunk.Length, attemptToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        if (
            response.Decompressed
            && response.Status is >= 200 and < 300
            && bytes.Length > 0
            && !IsCompleteJson(bytes)
        )
        {
            throw new InvalidDataException("The compressed body is truncated or corrupt.");
        }

        return bytes;
    }

    private static bool IsCompleteJson(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>Wraps a body stream so each read fails with a timeout after the body inactivity limit.</summary>
[SuppressMessage(
    "Performance",
    "CA1844:Provide memory-based overrides of async methods when subclassing 'Stream'",
    Justification = "The base Memory overload reads through the array overload, which holds the limit."
)]
internal sealed class InactivityStream : Stream
{
    private readonly Stream inner;
    private readonly Seams seams;
    private readonly CancellationToken callerToken;

    internal InactivityStream(Stream inner, Seams seams, CancellationToken callerToken)
    {
        this.inner = inner;
        this.seams = seams;
        this.callerToken = callerToken;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        var limit = Math.Max(1, seams.BodyInactivityLimit);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(
            callerToken,
            cancellationToken
        );
        var read = inner.ReadAsync(buffer, offset, count, cts.Token);
        if (!read.IsCompleted)
        {
            // Race the read against the limit instead of relying on the token: .NET Framework's response stream
            // doesn't look at it until the read completes.
            var delay = Task.Delay(
                TimeSpan.FromMilliseconds(Math.Min(limit, int.MaxValue - 1d)),
                cts.Token
            );
            if (await Task.WhenAny(read, delay).ConfigureAwait(false) != read)
            {
                Abandon(read, cts);
                callerToken.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException("The body stopped arriving.");
            }

            // The read finished first: stop the timer, which would otherwise run out its limit.
            cts.Cancel();
        }

        try
        {
            return await read.ConfigureAwait(false);
        }
        catch (OperationCanceledException error)
            when (!callerToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested
            )
        {
            throw new TimeoutException("The body stopped arriving.", error);
        }
    }

    // Asks the inner read to stop and observes how it ends, so a stream that fails later leaves no unobserved exception.
    private static void Abandon(Task<int> read, CancellationTokenSource source)
    {
        source.Cancel();
        _ = read.ContinueWith(
            static task => task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
