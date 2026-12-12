using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The API answered with a redirect, or with a success body that isn't JSON or doesn't decode. Never retryable.</summary>
public sealed class UnexpectedResponseException : AlsoAskedException
{
    internal UnexpectedResponseException(
        string message,
        ErrorContext context,
        RequestHistory history,
        int statusCode,
        string? contentType,
        string? bodyExcerpt,
        string? location,
        Exception? innerException = null
    )
        : base(message, context, innerException)
    {
        StatusCode = statusCode;
        RequestIds = history.RequestIds;
        RayIds = history.RayIds;
        Attempts = history.Attempts;
        IdempotencyKey = history.IdempotencyKey;
        ContentType = contentType;
        BodyExcerpt = bodyExcerpt;
        Location = location;
    }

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

    /// <summary>Gets the first 500 characters of the response body, or <see langword="null"/> for a typed error.</summary>
    public string? BodyExcerpt { get; }

    /// <summary>Gets the redirect's <c>Location</c> header, or <see langword="null"/>.</summary>
    public string? Location { get; }
}
