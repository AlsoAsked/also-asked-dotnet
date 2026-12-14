using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The API answered with an error. Specific types are chosen by the body's error type; this type itself covers any other response (no type, an unknown type, a proxy or Cloudflare page, a 413). Retryable for a 5xx except 525 and 526, but not from <see cref="AlsoAskedClient.PerformSearchAsync"/> once the search exists (see <see cref="AlsoAskedException.Retryable"/>).</summary>
public class ApiException : AlsoAskedException
{
    internal ApiException(string message, ApiDetail detail, Exception? innerException = null)
        : base(message, detail.Context, innerException)
    {
        ErrorType = detail.ErrorType;
        StatusCode = detail.StatusCode;
        RequestIds = detail.History.RequestIds;
        RayIds = detail.History.RayIds;
        Attempts = detail.History.Attempts;
        IdempotencyKey = detail.History.IdempotencyKey;
        ContentType = detail.ContentType;
        BodyExcerpt = detail.BodyExcerpt;
    }

    /// <summary>Gets the body's error type when it was a string, such as <c>validation</c>, or <see langword="null"/>.</summary>
    public string? ErrorType { get; }

    /// <summary>Gets the HTTP status of the last response.</summary>
    public int StatusCode { get; }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; }

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; }

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; }

    /// <summary>Gets the response's <c>Content-Type</c>, or <see langword="null"/>.</summary>
    public string? ContentType { get; }

    /// <summary>Gets the first 500 Unicode code points of the response body, or <see langword="null"/> for a typed error.</summary>
    public string? BodyExcerpt { get; }
}
