using System;
using AlsoAsked.Internal.Errors;

namespace AlsoAsked;

/// <summary>The base of every exception this SDK throws.</summary>
public class AlsoAskedException : Exception
{
    private readonly Func<string, string>? scrubber;

    internal AlsoAskedException(
        string message,
        ErrorContext? context = null,
        Exception? innerException = null
    )
        : base(message, innerException)
    {
        Retryable = context?.Retryable ?? false;
        RequestId = context?.RequestId;
        RayId = context?.Meta?.RayId;
        Credits = context?.Meta?.Credits;
        RateLimit = context?.Meta?.RateLimit;
        RetryAfter = context?.RetryAfter;
        SearchId = context?.SearchId;
        scrubber = context?.Scrubber;
    }

    /// <summary>
    /// Gets whether sending this exact call again is safe. It is <see langword="false"/> on every exception
    /// <see cref="AlsoAskedClient.PerformSearchAsync"/> throws once the search exists (a poll failed after the POST
    /// succeeded), whatever its type, because a second call creates and charges another search: call
    /// <see cref="AlsoAskedClient.WaitForSearchAsync"/> with <see cref="SearchId"/> instead. The exceptions of
    /// <see cref="AlsoAskedClient.WaitForSearchAsync"/> and of every other call keep their type's own value.
    /// </summary>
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

    /// <summary>
    /// Returns the exception as text, its cause chain included, with the client's own API key replaced by
    /// <c>[redacted]</c> in the SDK's text and transport causes: a handler of yours that quotes the request headers in
    /// an exception can't put the key in a log through this. Server-supplied response text is returned as received by
    /// the exception's properties. A key shorter than 8 characters isn't replaced, and neither is the key in text you
    /// read from an inner exception's own properties.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        var text = base.ToString();
        return scrubber is null ? text : scrubber(text);
    }
}
