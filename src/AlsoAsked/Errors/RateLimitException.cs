using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The rate limit was exceeded (429). Retryable, but not from <see cref="AlsoAskedClient.PerformSearchAsync"/> once the search exists (see <see cref="AlsoAskedException.Retryable"/>); wait for <see cref="AlsoAskedException.RetryAfter"/>.</summary>
public sealed class RateLimitException : ApiException
{
    internal RateLimitException(string message, ApiDetail detail)
        : base(message, detail) => Page = detail.Page;

    /// <summary>Gets the page to resume <see cref="AlsoAskedClient.IterateSearchesAsync"/> from, or <see langword="null"/> for other calls.</summary>
    public int? Page { get; }
}
