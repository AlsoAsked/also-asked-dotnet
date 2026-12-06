using System;
using System.Collections.Generic;

namespace AlsoAsked.Testing;

/// <summary>Signs webhook bodies for your own tests. Never use it to send events.</summary>
public static class WebhookSigner
{
    /// <summary>Gets a sample v1.1 webhook body: a completed one-term search, with synthetic values.</summary>
    public static ReadOnlyMemory<byte> SampleBody => throw new NotImplementedException();

    /// <summary>
    /// Returns the <c>X-AlsoAsked-Timestamp</c> and <c>X-AlsoAsked-Signature</c> headers for a body, as
    /// AlsoAsked signs it, ready for <see cref="Webhooks.Verify"/>.
    /// </summary>
    /// <param name="rawBody">The body to sign.</param>
    /// <param name="signingKey">The signing key the handler under test reads.</param>
    /// <param name="timestamp">The signing time; an old one makes a stale event.</param>
    /// <returns>The two headers, each with one value.</returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> SignWebhookForTesting(
        ReadOnlySpan<byte> rawBody,
        string signingKey,
        DateTimeOffset timestamp
    )
    {
        throw new NotImplementedException();
    }
}
