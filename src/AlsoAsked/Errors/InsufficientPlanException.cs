using System;

namespace AlsoAsked;

/// <summary>The account's plan doesn't include API access (402).</summary>
public sealed class InsufficientPlanException : ApiException
{
    internal InsufficientPlanException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
