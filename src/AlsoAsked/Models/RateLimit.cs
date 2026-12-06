using System;

namespace AlsoAsked;

/// <summary>The rate limit from a response's <c>X-RateLimit-*</c> headers.</summary>
public sealed class RateLimit
{
    internal RateLimit() { }

    /// <summary>Gets the number of requests allowed per window.</summary>
    public long Limit { get; internal init; }

    /// <summary>Gets the requests left in the window.</summary>
    public long Remaining { get; internal init; }

    /// <summary>Gets the end of the window. Not a retry time: after a 429, wait for <see cref="AlsoAskedException.RetryAfter"/>.</summary>
    public DateTimeOffset ResetAt { get; internal init; }
}
