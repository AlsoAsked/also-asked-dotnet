using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Internal.Http;

/// <summary>One request an attempt sends.</summary>
internal sealed class TransportRequest
{
    internal TransportRequest(
        HttpMethod method,
        Uri uri,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        byte[]? body
    )
    {
        Method = method;
        Uri = uri;
        Headers = headers;
        Body = body;
    }

    internal HttpMethod Method { get; }

    internal Uri Uri { get; }

    internal IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

    internal byte[]? Body { get; }
}

/// <summary>The headers of a response and a stream of its body, as the transport got them.</summary>
internal sealed class TransportResponse : IDisposable
{
    private readonly IDisposable? owner;

    internal TransportResponse(
        int status,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        Stream body,
        Uri? finalUri,
        IDisposable? owner
    )
    {
        Status = status;
        Headers = headers;
        Body = body;
        FinalUri = finalUri;
        this.owner = owner;
    }

    internal int Status { get; }

    internal IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

    internal Stream Body { get; }

    /// <summary>Gets the URI the response came from when it differs from the one sent, else null.</summary>
    internal Uri? FinalUri { get; }

    /// <summary>Gets a value indicating whether the HTTP stack decompressed the response body.</summary>
    internal bool Decompressed { get; init; }

    public void Dispose()
    {
        Body.Dispose();
        owner?.Dispose();
    }
}

/// <summary>
/// Sends one attempt. It throws <see cref="TimeoutException"/> when the headers don't arrive within the limit and
/// when the body stream's gap passes the body inactivity limit; an <see cref="OperationCanceledException"/> when the
/// token is cancelled; any other exception is a connection failure.
/// </summary>
internal interface IAttemptTransport
{
    public Task<TransportResponse> SendAsync(
        TransportRequest request,
        double timeToHeaders,
        CancellationToken cancellationToken
    );
}
