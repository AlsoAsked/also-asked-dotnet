using System;

namespace AlsoAsked.Internal.Errors;

/// <summary>What every SDK error carries from the response it ended on, and whether sending the call again is safe.</summary>
internal sealed class ErrorContext
{
    private static readonly TimeSpan LongestRetryAfter = TimeSpan.FromDays(365);

    internal ErrorContext(
        ResponseMeta? meta,
        double? retryAfterMilliseconds,
        string? searchId,
        bool retryable = false,
        Func<string, string>? scrubber = null
    )
    {
        Scrubber = scrubber;
        Meta = meta;
        RetryAfter = retryAfterMilliseconds is { } wait
            ? TimeSpan.FromMilliseconds(Math.Min(wait, LongestRetryAfter.TotalMilliseconds))
            : null;
        SearchId = searchId;
        Retryable = retryable;
    }

    /// <summary>Gets what removes the client's API key from the exception's <c>ToString()</c>, or null for none.</summary>
    internal Func<string, string>? Scrubber { get; }

    /// <summary>Gets the last response's metadata, or null when no response arrived.</summary>
    internal ResponseMeta? Meta { get; }

    /// <summary>Gets the last response's parsed <c>Retry-After</c>, or null.</summary>
    internal TimeSpan? RetryAfter { get; }

    internal string? SearchId { get; }

    internal bool Retryable { get; }
}
