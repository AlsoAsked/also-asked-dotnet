using System;

namespace AlsoAsked;

/// <summary>A signed webhook body is empty, not a JSON object, or undecodable. Answer it with a 2xx and log it: a retry rebuilds the same body.</summary>
public sealed class WebhookMalformedBodyException : AlsoAskedException
{
    internal WebhookMalformedBodyException(string message, Exception? innerException = null)
        : base(message, null, innerException) { }
}
