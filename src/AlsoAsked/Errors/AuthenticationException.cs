using System;

namespace AlsoAsked;

/// <summary>The API key is missing, disabled for API access (401) or invalid (403).</summary>
public sealed class AuthenticationException : ApiException
{
    internal AuthenticationException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
