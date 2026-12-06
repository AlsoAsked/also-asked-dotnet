using System;

namespace AlsoAsked;

/// <summary>The request timeout, the body inactivity limit or the cancellation deadline passed with no response. Retryable.</summary>
public sealed class ApiTimeoutException : ApiConnectionException
{
    internal ApiTimeoutException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
