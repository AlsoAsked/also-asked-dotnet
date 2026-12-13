using System;
using System.Threading;

namespace AlsoAsked.Internal.Requests;

/// <summary>What a caller asks the transport to send: fixed before the first attempt.</summary>
internal sealed class RequestSpec
{
    internal string Method { get; init; } = default!;

    /// <summary>Gets the path after the base URL, without the query.</summary>
    internal string Path { get; init; } = default!;

    /// <summary>Gets the query string with its leading <c>?</c>, or an empty string.</summary>
    internal string Query { get; init; } = string.Empty;

    /// <summary>Gets the JSON body writer for a POST.</summary>
    internal Func<bool, byte[]>? Body { get; init; }

    /// <summary>Gets the key sent as the <c>Idempotency-Key</c> header: set only by the POST /search builder.</summary>
    internal string? IdempotencyKeyHeader { get; init; }

    /// <summary>Gets the key carried into <see cref="AlsoAsked.ResponseMeta"/> and errors: a search's POST and its polls set it.</summary>
    internal string? MetaIdempotencyKey { get; init; }

    /// <summary>Gets the time to headers of each attempt, in milliseconds.</summary>
    internal double RequestTimeout { get; init; }

    /// <summary>Gets a value indicating whether <c>RequestTimeout</c> is the default.</summary>
    internal bool TimeoutIsDefault { get; init; }

    internal int MaxRetries { get; init; }

    internal double MaxRetryWait { get; init; }

    internal CancellationToken CancellationToken { get; init; }

    /// <summary>Gets the wait-timeout bound of a perform, wait or poll.</summary>
    internal Bound? WaitBound { get; init; }

    /// <summary>
    /// Gets a value indicating whether this is <c>waitForSearch</c>'s first GET: its first attempt is sent even when
    /// the wait bound has passed, and the wait bound cuts neither its time to headers nor its body read.
    /// </summary>
    internal bool FirstAttemptAtOnce { get; init; }

    /// <summary>Gets the search POST or poll this request is, or null.</summary>
    internal SearchCall? Search { get; init; }

    /// <summary>Gets the page an iterator request asks for, which a rate limit error carries to resume from.</summary>
    internal int? IteratorPage { get; init; }

    /// <summary>Gets the search a DELETE removes, which a retried DELETE confirms with one GET.</summary>
    internal string? DeleteSearchId { get; init; }
}
