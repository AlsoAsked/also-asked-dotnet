using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The search isn't in the search history (404).</summary>
public sealed class NotFoundException : ApiException
{
    internal NotFoundException(string message, ApiDetail detail)
        : base(message, detail) { }
}
