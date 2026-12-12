using System;

namespace AlsoAsked;

/// <summary>The client or a webhook helper is set up wrongly: a bad API key, an unknown key prefix, an environment that doesn't match the key, a blank webhook signing key, or an option the HTTP stack can't honour. Never retryable.</summary>
public sealed class ConfigurationException : AlsoAskedException
{
    internal ConfigurationException(string message, Exception? innerException = null)
        : base(message, null, innerException) { }
}
