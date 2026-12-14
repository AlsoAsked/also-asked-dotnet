using System;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The request timeout or the body inactivity limit passed with no response. Retryable, but not from <see cref="AlsoAskedClient.PerformSearchAsync"/> once the search exists (see <see cref="AlsoAskedException.Retryable"/>).</summary>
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
