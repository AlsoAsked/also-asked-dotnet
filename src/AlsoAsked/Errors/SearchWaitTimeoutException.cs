using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The wait ended while the search was still running. Call <see cref="AlsoAskedClient.WaitForSearchAsync"/> with its ID; don't perform it again.</summary>
public sealed class SearchWaitTimeoutException : AlsoAskedException
{
    internal SearchWaitTimeoutException(
        string message,
        ErrorContext context,
        Search? lastSearch,
        string? idempotencyKey
    )
        : base(message, context)
    {
        LastSearch = lastSearch;
        IdempotencyKey = idempotencyKey;
    }

    /// <summary>Gets the last state of the search seen, or <see langword="null"/>.</summary>
    public Search? LastSearch { get; }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; }
}
