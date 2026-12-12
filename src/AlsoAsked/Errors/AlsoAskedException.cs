using System;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The base of every exception this SDK throws.</summary>
public class AlsoAskedException : Exception
{
    internal AlsoAskedException(
        string message,
        ErrorContext? context = null,
        Exception? innerException = null
    )
        : base(message, innerException)
    {
        Retryable = context?.Retryable ?? false;
        RequestId = context?.Meta?.RequestId;
        RayId = context?.Meta?.RayId;
        Credits = context?.Meta?.Credits;
        RateLimit = context?.Meta?.RateLimit;
        RetryAfter = context?.RetryAfter;
        SearchId = context?.SearchId;
    }

    /// <summary>Gets whether sending this exact call again is safe.</summary>
    public bool Retryable { get; }

    /// <summary>Gets the last <c>X-Request-Id</c> that had a value, for support, or <see langword="null"/>.</summary>
    public string? RequestId { get; }

    /// <summary>Gets the last Cloudflare Ray ID, or <see langword="null"/>.</summary>
    public string? RayId { get; }

    /// <summary>Gets the last response's <c>X-AlsoAsked-Credits</c>, or <see langword="null"/> when absent.</summary>
    public long? Credits { get; }

    /// <summary>Gets the last response's rate limit, or <see langword="null"/> when any of its headers was missing.</summary>
    public RateLimit? RateLimit { get; }

    /// <summary>Gets the last response's parsed <c>Retry-After</c>, as a <see cref="TimeSpan"/>, or <see langword="null"/> when it had none.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Gets the search ID when the call was waiting on a known search, or <see langword="null"/>.</summary>
    public string? SearchId { get; }
}
