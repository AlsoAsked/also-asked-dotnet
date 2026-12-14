using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>No response arrived (connect failure, reset, TLS) after the retries, or a success body was cut off mid-transfer. Retryable, but not from <see cref="AlsoAskedClient.PerformSearchAsync"/> once the search exists (see <see cref="AlsoAskedException.Retryable"/>).</summary>
public class ApiConnectionException : AlsoAskedException
{
    internal ApiConnectionException(
        string message,
        ErrorContext context,
        RequestHistory history,
        Exception? innerException = null
    )
        : base(message, context, innerException)
    {
        RequestIds = history.RequestIds;
        RayIds = history.RayIds;
        Attempts = history.Attempts;
        IdempotencyKey = history.IdempotencyKey;
    }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; }

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; }

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; }
}
