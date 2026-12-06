using System;

namespace AlsoAsked;

/// <summary>The idempotency key was already used for a different search (422). Use a new key for a new search.</summary>
public sealed class IdempotencyKeyMismatchException : ApiException
{
    internal IdempotencyKeyMismatchException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
