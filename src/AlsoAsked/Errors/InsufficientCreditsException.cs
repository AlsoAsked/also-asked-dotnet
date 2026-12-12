using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The account doesn't have enough credits (402).</summary>
public sealed class InsufficientCreditsException : ApiException
{
    internal InsufficientCreditsException(string message, ApiDetail detail)
        : base(message, detail) { }
}
