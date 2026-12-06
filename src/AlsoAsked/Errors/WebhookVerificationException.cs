using System;

namespace AlsoAsked;

/// <summary>A webhook request isn't an authentic, recent AlsoAsked event; <see cref="Reason"/> says why. Answer it with 401.</summary>
public sealed class WebhookVerificationException : AlsoAskedException
{
    internal WebhookVerificationException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    /// <summary>Gets why verification failed, a <see cref="WebhookVerificationReason"/> value.</summary>
    public string Reason { get; internal init; } = string.Empty;
}
