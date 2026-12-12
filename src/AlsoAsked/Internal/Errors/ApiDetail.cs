namespace AlsoAsked.Internal.Errors;

/// <summary>What an <see cref="ApiException"/> of any class carries.</summary>
/// <param name="Context">What every error carries.</param>
/// <param name="History">The requests the call sent.</param>
/// <param name="StatusCode">The HTTP status of the last response.</param>
/// <param name="ErrorType">The body's error type, or null.</param>
/// <param name="ContentType">The response's <c>Content-Type</c> for an untyped error, or null.</param>
/// <param name="BodyExcerpt">The start of the body of an untyped error, or null.</param>
/// <param name="Page">The page of an iterator request, which a rate limit error carries to resume from, or null.</param>
internal sealed record ApiDetail(
    ErrorContext Context,
    RequestHistory History,
    int StatusCode,
    string? ErrorType,
    string? ContentType,
    string? BodyExcerpt,
    int? Page = null
);
