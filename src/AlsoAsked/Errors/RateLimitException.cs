using System;

namespace AlsoAsked;

/// <summary>The rate limit was exceeded (429). Retryable; wait for <see cref="AlsoAskedException.RetryAfter"/>.</summary>
public sealed class RateLimitException : ApiException
{
    internal RateLimitException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the page to resume <see cref="AlsoAskedClient.IterateSearchesAsync"/> from, or <see langword="null"/> for other calls.</summary>
    public int? Page { get; internal init; }
}
