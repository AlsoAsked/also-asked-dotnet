using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>No API endpoint exists at the path (404); check that the base URL includes the API version, such as <c>/v1.1</c>.</summary>
public sealed class UnknownEndpointException : ApiException
{
    internal UnknownEndpointException(string message, ApiDetail detail)
        : base(message, detail) { }
}
