using System;

namespace AlsoAsked;

/// <summary>The search being waited on was deleted.</summary>
public sealed class SearchDeletedException : AlsoAskedException
{
    internal SearchDeletedException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; internal init; }
}
