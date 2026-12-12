using System;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The request timeout, the body inactivity limit or the cancellation deadline passed with no response. Retryable.</summary>
public sealed class ApiTimeoutException : ApiConnectionException
{
    internal ApiTimeoutException(
        string message,
        ErrorContext context,
        RequestHistory history,
        Exception? innerException = null
    )
        : base(message, context, history, innerException) { }
}
