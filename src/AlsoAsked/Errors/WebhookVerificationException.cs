namespace AlsoAsked;

/// <summary>A webhook request failed verification: a header is missing or malformed, its timestamp is outside the allowed window, or its signature doesn't match the body; <see cref="Reason"/> says why. Answer it with 401.</summary>
public sealed class WebhookVerificationException : AlsoAskedException
{
    internal WebhookVerificationException(string message, string reason)
        : base(message) => Reason = reason;

    /// <summary>Gets why verification failed, a <see cref="WebhookVerificationReason"/> value.</summary>
    public string Reason { get; }
}
