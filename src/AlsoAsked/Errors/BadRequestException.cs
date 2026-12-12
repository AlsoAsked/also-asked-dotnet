using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The request body wasn't valid JSON (400).</summary>
public sealed class BadRequestException : ApiException
{
    internal BadRequestException(string message, ApiDetail detail)
        : base(message, detail) { }
}
