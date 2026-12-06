using System;

namespace AlsoAsked;

/// <summary>A call argument failed a local check; nothing was sent. Never retryable.</summary>
public sealed class InvalidArgumentException : AlsoAskedException
{
    internal InvalidArgumentException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the name of the parameter that failed, as this SDK spells it.</summary>
    public string Argument { get; internal init; } = string.Empty;
}
