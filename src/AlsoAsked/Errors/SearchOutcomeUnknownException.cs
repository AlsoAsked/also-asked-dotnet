using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>A search call ended without a usable response after an ambiguous attempt, so the search may have been created and charged. Not retryable as a new call: to get the search without paying twice, call the same method again with the same terms in the same order, the same options and <see cref="IdempotencyKey"/>, before <see cref="RetryBefore"/>.</summary>
public sealed class SearchOutcomeUnknownException : AlsoAskedException
{
    internal SearchOutcomeUnknownException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the idempotency key the search was sent with; resend with it.</summary>
    public string IdempotencyKey { get; internal init; } = string.Empty;

    /// <summary>Gets the terms and options as sent, for the safe resend.</summary>
    public SearchInputs SearchInputs { get; internal init; } = null!;

    /// <summary>Gets when the first attempt was sent.</summary>
    public DateTimeOffset FirstSentAt { get; internal init; }

    /// <summary>Gets the time until which a resend with <see cref="IdempotencyKey"/> returns the same search: 24 hours after the first attempt.</summary>
    public DateTimeOffset RetryBefore { get; internal init; }

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; internal init; }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; internal init; } = [];

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; internal init; } = [];
}
