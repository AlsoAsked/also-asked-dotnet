using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>No response arrived (connect failure, reset, TLS) after the retries, or a success body was cut off mid-transfer. Retryable.</summary>
public class ApiConnectionException : AlsoAskedException
{
    internal ApiConnectionException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; internal init; } = [];

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; internal init; } = [];

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; internal init; }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; internal init; }
}
