namespace AlsoAsked;

/// <summary>A webhook body was longer than its cap. Answer it with 413 and log it.</summary>
public sealed class WebhookBodyTooLargeException : AlsoAskedException
{
    internal WebhookBodyTooLargeException(string message, long maxBodyBytes)
        : base(message) => MaxBodyBytes = maxBodyBytes;

    /// <summary>Gets the cap, in bytes, that the body exceeded.</summary>
    public long MaxBodyBytes { get; }
}
