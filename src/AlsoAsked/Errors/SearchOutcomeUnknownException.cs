using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>A search call ended without a usable response after an ambiguous attempt, so the search may have been created and charged. Not retryable as a new call: to get the search without paying twice, call the same method again with the same terms in the same order, the same options and <see cref="IdempotencyKey"/>, before <see cref="RetryBefore"/>.</summary>
public sealed class SearchOutcomeUnknownException : AlsoAskedException
{
    internal SearchOutcomeUnknownException(
        string message,
        ErrorContext context,
        RequestHistory history,
        string idempotencyKey,
        SearchInputs searchInputs,
        DateTimeOffset firstSentAt,
        DateTimeOffset retryBefore,
        Exception? innerException = null
    )
        : base(message, context, innerException)
    {
        IdempotencyKey = idempotencyKey;
        SearchInputs = searchInputs;
        FirstSentAt = firstSentAt;
        RetryBefore = retryBefore;
        Attempts = history.Attempts;
        RequestIds = history.RequestIds;
        RayIds = history.RayIds;
    }

    /// <summary>Gets the idempotency key the search was sent with; resend with it.</summary>
    public string IdempotencyKey { get; }

    /// <summary>Gets the terms and options as sent, for the safe resend.</summary>
    public SearchInputs SearchInputs { get; }

    /// <summary>Gets when the first attempt was sent.</summary>
    public DateTimeOffset FirstSentAt { get; }

    /// <summary>Gets the time until which a resend with <see cref="IdempotencyKey"/> returns the same search: 24 hours after the first attempt.</summary>
    public DateTimeOffset RetryBefore { get; }

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; }

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; }
}
