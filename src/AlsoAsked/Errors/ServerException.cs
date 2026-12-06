using System;

namespace AlsoAsked;

/// <summary>The API failed with a typed server error (500). The request that got it created no charged search, or its incomplete terms were set to error and refunded. Retryable.</summary>
public sealed class ServerException : ApiException
{
    internal ServerException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
