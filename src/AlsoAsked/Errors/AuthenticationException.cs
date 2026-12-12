using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The API key is missing, disabled for API access (401) or invalid (403).</summary>
public sealed class AuthenticationException : ApiException
{
    internal AuthenticationException(string message, ApiDetail detail)
        : base(message, detail) { }
}
