using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>The API answered with a redirect, or with a success body that isn't JSON or doesn't decode. Never retryable.</summary>
public sealed class UnexpectedResponseException : AlsoAskedException
{
    internal UnexpectedResponseException(string message, Exception? innerException = null)
        : base(message, innerException) { }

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

    /// <summary>Gets the redirect's <c>Location</c> header, or <see langword="null"/>.</summary>
    public string? Location { get; internal init; }
}
