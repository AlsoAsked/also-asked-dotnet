using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The endpoint doesn't accept the method (405).</summary>
public sealed class MethodNotAllowedException : ApiException
{
    internal MethodNotAllowedException(string message, ApiDetail detail, string? allow)
        : base(message, detail) => Allow = allow;

    /// <summary>Gets the response's <c>Allow</c> header, or <see langword="null"/>.</summary>
    public string? Allow { get; }
}
