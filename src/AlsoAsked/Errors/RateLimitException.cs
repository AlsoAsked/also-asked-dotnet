using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The rate limit was exceeded (429). Retryable; wait for <see cref="AlsoAskedException.RetryAfter"/>.</summary>
public sealed class RateLimitException : ApiException
{
    private readonly ApiDetail detail;

    internal RateLimitException(string message, ApiDetail detail, int? page = null)
        : base(message, detail)
    {
        this.detail = detail;
        Page = page;
    }

    /// <summary>Returns the same error with the page to resume from.</summary>
    /// <param name="page">The page whose request was rate limited.</param>
    /// <returns>The error, rebuilt with <see cref="Page"/> set.</returns>
    internal RateLimitException WithPage(int page) => new(Message, detail, page);

    /// <summary>Gets the page to resume <see cref="AlsoAskedClient.IterateSearchesAsync"/> from, or <see langword="null"/> for other calls.</summary>
    public int? Page { get; }
}
