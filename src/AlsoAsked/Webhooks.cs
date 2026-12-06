using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked;

/// <summary>Verifies and parses AlsoAsked webhook events.</summary>
/// <remarks>
/// Verify inside the request handler, then queue the event or its search ID, never the raw request: the signature
/// is checked against a 300-second tolerance. Answer a <see cref="WebhookVerificationException"/> with 401, a
/// <see cref="WebhookMalformedBodyException"/> with a 2xx and a log line, and a
/// <see cref="WebhookBodyTooLargeException"/> with 413. One signing key signs live and sandbox events, so compare
/// <see cref="WebhookEvent.Environment"/> with the environment your app is set up for.
/// </remarks>
public static class Webhooks
{
    /// <summary>Verifies a webhook request's raw body and headers, then parses the event.</summary>
    /// <typeparam name="TValues">
    /// The type of each header's values, such as <c>StringValues</c> in ASP.NET Core or
    /// <see cref="IEnumerable{T}"/> of <see cref="string"/> in <c>HttpHeaders</c>. A header with several values uses
    /// its first.
    /// </typeparam>
    /// <param name="rawBody">The body exactly as received, never parsed and re-serialised.</param>
    /// <param name="headers">The request headers; names are matched case-insensitively.</param>
    /// <param name="signingKey">
    /// The webhook signing key, usually from <c>ALSOASKED_WEBHOOK_SIGNING_KEY</c>. It never appears in any message.
    /// </param>
    /// <returns>The event.</returns>
    /// <exception cref="ConfigurationException">The signing key is empty or has surrounding whitespace.</exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    public static WebhookEvent Verify<TValues>(
        ReadOnlySpan<byte> rawBody,
        IEnumerable<KeyValuePair<string, TValues>> headers,
        string signingKey
    )
        where TValues : IEnumerable<string?>
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Reads a webhook request's body from a stream, under a cap, then verifies it with its headers and parses the
    /// event. The body is never read synchronously, as ASP.NET Core requires.
    /// </summary>
    /// <typeparam name="TValues">
    /// The type of each header's values, such as <c>StringValues</c> in ASP.NET Core. A header with several values
    /// uses its first.
    /// </typeparam>
    /// <param name="body">The request body, such as <c>HttpRequest.Body</c>. It is read to the end, not closed.</param>
    /// <param name="headers">The request headers; names are matched case-insensitively.</param>
    /// <param name="signingKey">
    /// The webhook signing key, usually from <c>ALSOASKED_WEBHOOK_SIGNING_KEY</c>. It never appears in any message.
    /// </param>
    /// <param name="maxBodyBytes">
    /// The most bytes to read before throwing <see cref="WebhookBodyTooLargeException"/>; 1 GiB by default.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The event.</returns>
    /// <exception cref="ConfigurationException">The signing key is empty or has surrounding whitespace.</exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    /// <exception cref="WebhookBodyTooLargeException">The body is longer than <paramref name="maxBodyBytes"/>.</exception>
    public static Task<WebhookEvent> VerifyAsync<TValues>(
        Stream body,
        IEnumerable<KeyValuePair<string, TValues>> headers,
        string signingKey,
        long maxBodyBytes = 1_073_741_824,
        CancellationToken cancellationToken = default
    )
        where TValues : IEnumerable<string?>
    {
        throw new NotImplementedException();
    }
}
