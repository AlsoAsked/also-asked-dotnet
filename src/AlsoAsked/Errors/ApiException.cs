using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>The API answered with an error. Specific types are chosen by the body's error type; this type itself covers any other response (no type, an unknown type, a proxy or Cloudflare page, a 413). Retryable for a 5xx except 525 and 526.</summary>
public class ApiException : AlsoAskedException
{
    internal ApiException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets the body's error type when it was a string, such as <c>validation</c>, or <see langword="null"/>.</summary>
    public string? ErrorType { get; internal init; }

    /// <summary>Gets the HTTP status of the last response.</summary>
    public int StatusCode { get; internal init; }

    /// <summary>Gets every request ID seen, in order.</summary>
    public IReadOnlyList<string> RequestIds { get; internal init; } = [];

    /// <summary>Gets every Ray ID seen, in order.</summary>
    public IReadOnlyList<string> RayIds { get; internal init; } = [];

    /// <summary>Gets the number of attempts sent.</summary>
    public int Attempts { get; internal init; }

    /// <summary>Gets the idempotency key the call sent, or <see langword="null"/> for calls that send none.</summary>
    public string? IdempotencyKey { get; internal init; }

    /// <summary>Gets the response's <c>Content-Type</c>, or <see langword="null"/>.</summary>
    public string? ContentType { get; internal init; }

    /// <summary>Gets the first 500 characters of the response body, or <see langword="null"/> for a typed error.</summary>
    public string? BodyExcerpt { get; internal init; }
}
