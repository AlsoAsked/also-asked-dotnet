using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Validation;
using AlsoAsked.Internal.WebhookEvents;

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
    // The longest array (Array.MaxLength), which is what the buffer holding the body can grow to.
    private const long LongestBuffer = 0x7FFFFFC7;

    /// <summary>Verifies a webhook request's raw body and headers, then parses the event.</summary>
    /// <remarks>
    /// This overload takes headers with several values each, such as ASP.NET Core's <c>HttpRequest.Headers</c>.
    /// Headers with one string value each, such as a <see cref="Dictionary{TKey, TValue}"/> of <see cref="string"/>,
    /// use <see cref="Verify(ReadOnlySpan{byte}, IEnumerable{KeyValuePair{string, string}}, string)"/>.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    /// using AlsoAsked.Testing;
    ///
    /// var signingKey = Environment.GetEnvironmentVariable("ALSOASKED_WEBHOOK_SIGNING_KEY") ?? "";
    ///
    /// // Returns the HTTP status to answer a delivery with.
    /// int Handle(
    ///     ReadOnlyMemory&lt;byte&gt; rawBody,
    ///     IReadOnlyDictionary&lt;string, IReadOnlyList&lt;string&gt;&gt; headers,
    ///     string appEnvironment
    /// )
    /// {
    ///     try
    ///     {
    ///         var webhookEvent = Webhooks.Verify(rawBody.Span, headers, signingKey);
    ///         if (webhookEvent.Environment != appEnvironment)
    ///         {
    ///             Console.WriteLine(
    ///                 $"Ignored an event from {webhookEvent.Environment ?? "an unknown environment"}"
    ///             );
    ///             return 200;
    ///         }
    ///         Console.WriteLine($"Event {webhookEvent.EventId} for search {webhookEvent.Search.Id}");
    ///         return 200;
    ///     }
    ///     catch (WebhookVerificationException e)
    ///     {
    ///         Console.WriteLine($"Rejected: {e.Reason}");
    ///         return 401;
    ///     }
    ///     catch (WebhookMalformedBodyException)
    ///     {
    ///         Console.WriteLine("Malformed body; log it and answer 2xx so it is not redelivered");
    ///         return 200;
    ///     }
    /// }
    ///
    /// var body = WebhookSigner.SampleBody;
    /// var signed = WebhookSigner.SignWebhookForTesting(body.Span, signingKey, DateTimeOffset.UtcNow);
    ///
    /// // A delivery without the signature headers is rejected.
    /// Handle(
    ///     body,
    ///     new Dictionary&lt;string, IReadOnlyList&lt;string&gt;&gt;(StringComparer.OrdinalIgnoreCase)
    ///     {
    ///         ["content-type"] = ["application/json"],
    ///     },
    ///     ApiEnvironment.Live
    /// );
    ///
    /// // A signed delivery from another environment is acknowledged and ignored.
    /// Handle(body, signed, ApiEnvironment.Sandbox);
    ///
    /// // A signed delivery from this app's environment is accepted.
    /// Handle(body, signed, ApiEnvironment.Live);
    /// </code>
    /// </example>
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
    /// <exception cref="ConfigurationException">
    /// The signing key is empty, or starts or ends with a space or a character outside printable ASCII.
    /// </exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    public static WebhookEvent Verify<TValues>(
        ReadOnlySpan<byte> rawBody,
        IEnumerable<KeyValuePair<string, TValues>> headers,
        string signingKey
    )
        where TValues : IEnumerable<string?>
    {
        return VerifyCore(rawBody, HeaderLookup(headers), signingKey, DefaultNow);
    }

    /// <summary>Verifies a webhook request's raw body and headers, then parses the event.</summary>
    /// <remarks>
    /// This overload takes headers with one string value each, so a <see cref="Dictionary{TKey, TValue}"/> of
    /// <see cref="string"/> passes directly. It behaves exactly as
    /// <see cref="Verify{TValues}(ReadOnlySpan{byte}, IEnumerable{KeyValuePair{string, TValues}}, string)"/> given the
    /// same headers with one value each.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    /// using AlsoAsked.Testing;
    ///
    /// var signingKey = Environment.GetEnvironmentVariable("ALSOASKED_WEBHOOK_SIGNING_KEY") ?? "";
    ///
    /// // Returns the HTTP status to answer a delivery with.
    /// int Handle(
    ///     ReadOnlyMemory&lt;byte&gt; rawBody,
    ///     IReadOnlyDictionary&lt;string, IReadOnlyList&lt;string&gt;&gt; headers,
    ///     string appEnvironment
    /// )
    /// {
    ///     try
    ///     {
    ///         var webhookEvent = Webhooks.Verify(rawBody.Span, headers, signingKey);
    ///         if (webhookEvent.Environment != appEnvironment)
    ///         {
    ///             Console.WriteLine(
    ///                 $"Ignored an event from {webhookEvent.Environment ?? "an unknown environment"}"
    ///             );
    ///             return 200;
    ///         }
    ///         Console.WriteLine($"Event {webhookEvent.EventId} for search {webhookEvent.Search.Id}");
    ///         return 200;
    ///     }
    ///     catch (WebhookVerificationException e)
    ///     {
    ///         Console.WriteLine($"Rejected: {e.Reason}");
    ///         return 401;
    ///     }
    ///     catch (WebhookMalformedBodyException)
    ///     {
    ///         Console.WriteLine("Malformed body; log it and answer 2xx so it is not redelivered");
    ///         return 200;
    ///     }
    /// }
    ///
    /// var body = WebhookSigner.SampleBody;
    /// var signed = WebhookSigner.SignWebhookForTesting(body.Span, signingKey, DateTimeOffset.UtcNow);
    ///
    /// // A delivery without the signature headers is rejected.
    /// Handle(
    ///     body,
    ///     new Dictionary&lt;string, IReadOnlyList&lt;string&gt;&gt;(StringComparer.OrdinalIgnoreCase)
    ///     {
    ///         ["content-type"] = ["application/json"],
    ///     },
    ///     ApiEnvironment.Live
    /// );
    ///
    /// // A signed delivery from another environment is acknowledged and ignored.
    /// Handle(body, signed, ApiEnvironment.Sandbox);
    ///
    /// // A signed delivery from this app's environment is accepted.
    /// Handle(body, signed, ApiEnvironment.Live);
    /// </code>
    /// </example>
    /// <param name="rawBody">The body exactly as received, never parsed and re-serialised.</param>
    /// <param name="headers">
    /// The request headers, one value each; names are matched case-insensitively.
    /// </param>
    /// <param name="signingKey">
    /// The webhook signing key, usually from <c>ALSOASKED_WEBHOOK_SIGNING_KEY</c>. It never appears in any message.
    /// </param>
    /// <returns>The event.</returns>
    /// <exception cref="ConfigurationException">
    /// The signing key is empty, or starts or ends with a space or a character outside printable ASCII.
    /// </exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    public static WebhookEvent Verify(
        ReadOnlySpan<byte> rawBody,
        IEnumerable<KeyValuePair<string, string>> headers,
        string signingKey
    )
    {
        return VerifyCore(rawBody, HeaderLookup(headers), signingKey, DefaultNow);
    }

    /// <summary>
    /// Reads a webhook request's body from a stream, under a cap, then verifies it with its headers and parses the
    /// event. The body is never read synchronously, as ASP.NET Core requires.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This overload takes headers with several values each, such as ASP.NET Core's <c>HttpRequest.Headers</c>.
    /// Headers with one string value each, such as a <see cref="Dictionary{TKey, TValue}"/> of <see cref="string"/>,
    /// use <see cref="VerifyAsync(Stream, IEnumerable{KeyValuePair{string, string}}, string, long, CancellationToken)"/>.
    /// </para>
    /// <para>
    /// Deliveries reach 250 MB (about 1,000 terms at depth 3). A cap below your largest body fails valid events with
    /// <see cref="WebhookBodyTooLargeException"/>, which your handler answers with a 413, and AlsoAsked then retries the
    /// delivery for about 45 minutes, so leave <c>maxBodyBytes</c> at its default of 1 GiB unless you have a reason. In
    /// ASP.NET Core, Kestrel's own limit of 30,000,000 bytes applies before this method reads anything: raise it for
    /// the endpoint first, with <c>[RequestSizeLimit]</c>, <c>DisableRequestSizeLimit</c> or
    /// <c>IHttpMaxRequestBodySizeFeature</c>.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using System.Collections.Concurrent;
    /// using System.Threading.Channels;
    /// using AlsoAsked;
    /// using Microsoft.AspNetCore.Mvc;
    ///
    /// var builder = WebApplication.CreateBuilder(args);
    /// builder.Services.AddSingleton(_ =&gt; AlsoAskedClient.FromEnvironmentVariables());
    /// builder.Services.AddSingleton(Channel.CreateUnbounded&lt;string&gt;());
    /// builder.Services.AddSingleton&lt;SearchesThisAppMade&gt;();
    /// var signingKey = builder.Configuration["ALSOASKED_WEBHOOK_SIGNING_KEY"]
    ///     ?? throw new InvalidOperationException("Set ALSOASKED_WEBHOOK_SIGNING_KEY.");
    /// var app = builder.Build();
    ///
    /// // Deliveries reach 250 MB: raise Kestrel's 30,000,000-byte limit here and keep VerifyAsync's 1 GiB cap, or valid events get a 413.
    /// app.MapPost(
    ///     "/webhooks/alsoasked",
    ///     [RequestSizeLimit(1_073_741_824)]
    ///     async (
    ///         HttpContext context,
    ///         AlsoAskedClient client,
    ///         Channel&lt;string&gt; searchIds,
    ///         SearchesThisAppMade searches,
    ///         ILogger&lt;Program&gt; logger
    ///     ) =&gt;
    ///     {
    ///         try
    ///         {
    ///             var webhookEvent = await Webhooks.VerifyAsync(
    ///                 context.Request.Body,
    ///                 context.Request.Headers,
    ///                 signingKey,
    ///                 cancellationToken: context.RequestAborted
    ///             );
    ///
    ///             // One key signs live and sandbox events: ignore the other environment's. A v1 body has
    ///             // no environment; accept it only for a search this app made.
    ///             var ours = webhookEvent.Environment is null
    ///                 ? searches.Contains(webhookEvent.Search.Id)
    ///                 : webhookEvent.Environment == client.Environment;
    ///             if (!ours)
    ///                 return Results.NoContent();
    ///
    ///             // Queue the search ID, never the raw request, and answer within 30 seconds.
    ///             await searchIds.Writer.WriteAsync(webhookEvent.Search.Id, context.RequestAborted);
    ///             logger.LogInformation("Queued search {SearchId}", webhookEvent.Search.Id);
    ///             return Results.NoContent();
    ///         }
    ///         catch (WebhookVerificationException e)
    ///         {
    ///             logger.LogWarning("Webhook not verified: {Reason}", e.Reason);
    ///             return Results.Unauthorized();
    ///         }
    ///         catch (WebhookMalformedBodyException e)
    ///         {
    ///             // A retry rebuilds the same body, so answer 2xx.
    ///             logger.LogError(e, "Webhook body unusable");
    ///             return Results.NoContent();
    ///         }
    ///         catch (WebhookBodyTooLargeException e)
    ///         {
    ///             logger.LogError(e, "Webhook body over {MaxBodyBytes} bytes", e.MaxBodyBytes);
    ///             return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    ///         }
    ///     }
    /// );
    ///
    /// app.Run();
    ///
    /// // Stands in for the app's own record of the searches it started.
    /// internal sealed class SearchesThisAppMade
    /// {
    ///     private readonly ConcurrentDictionary&lt;string, bool&gt; _ids = new(StringComparer.Ordinal);
    ///
    ///     public void Add(string searchId) =&gt; _ids[searchId] = true;
    ///
    ///     public bool Contains(string searchId) =&gt; _ids.ContainsKey(searchId);
    /// }
    /// </code>
    /// </example>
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
    /// The most bytes to read before throwing <see cref="WebhookBodyTooLargeException"/>; 1 GiB by default, so leave it
    /// unless you have a reason: a cap below your largest body makes valid events fail with
    /// <see cref="WebhookBodyTooLargeException"/> and a 413, and AlsoAsked then retries them for about 45 minutes. The
    /// body is held in one buffer, so a value above 2,147,483,591 bytes (the longest array) is an
    /// <see cref="InvalidArgumentException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The event.</returns>
    /// <exception cref="ConfigurationException">
    /// The signing key is empty, or starts or ends with a space or a character outside printable ASCII.
    /// </exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    /// <exception cref="WebhookBodyTooLargeException">The body is longer than <paramref name="maxBodyBytes"/>.</exception>
    /// <exception cref="InvalidArgumentException"><paramref name="maxBodyBytes"/> is negative or above 2,147,483,591.</exception>
    [SuppressMessage(
        "ApiDesign",
        "RS0026:Do not add multiple public overloads with optional parameters",
        Justification = "The overloads differ in the required headers parameter, so the optional ones never decide "
            + "between them (review)."
    )]
    public static async Task<WebhookEvent> VerifyAsync<TValues>(
        Stream body,
        IEnumerable<KeyValuePair<string, TValues>> headers,
        string signingKey,
        long maxBodyBytes = Defaults.WebhookMaxBodyBytes,
        CancellationToken cancellationToken = default
    )
        where TValues : IEnumerable<string?>
    {
        return await VerifyStreamAsync(
                body,
                HeaderLookup(headers),
                signingKey,
                maxBodyBytes,
                DefaultNow,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a webhook request's body from a stream, under a cap, then verifies it with its headers and parses the
    /// event. The body is never read synchronously.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This overload takes headers with one string value each, so a <see cref="Dictionary{TKey, TValue}"/> of
    /// <see cref="string"/> passes directly. It behaves exactly as
    /// <see cref="VerifyAsync{TValues}(Stream, IEnumerable{KeyValuePair{string, TValues}}, string, long, CancellationToken)"/>
    /// given the same headers with one value each.
    /// </para>
    /// <para>
    /// Deliveries reach 250 MB (about 1,000 terms at depth 3). A cap below your largest body fails valid events with
    /// <see cref="WebhookBodyTooLargeException"/>, which your handler answers with a 413, and AlsoAsked then retries the
    /// delivery for about 45 minutes, so leave <c>maxBodyBytes</c> at its default of 1 GiB unless you have a reason. In
    /// ASP.NET Core, Kestrel's own limit of 30,000,000 bytes applies before this method reads anything: raise it for
    /// the endpoint first, with <c>[RequestSizeLimit]</c>, <c>DisableRequestSizeLimit</c> or
    /// <c>IHttpMaxRequestBodySizeFeature</c>.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using System.Collections.Concurrent;
    /// using System.Threading.Channels;
    /// using AlsoAsked;
    /// using Microsoft.AspNetCore.Mvc;
    ///
    /// var builder = WebApplication.CreateBuilder(args);
    /// builder.Services.AddSingleton(_ =&gt; AlsoAskedClient.FromEnvironmentVariables());
    /// builder.Services.AddSingleton(Channel.CreateUnbounded&lt;string&gt;());
    /// builder.Services.AddSingleton&lt;SearchesThisAppMade&gt;();
    /// var signingKey = builder.Configuration["ALSOASKED_WEBHOOK_SIGNING_KEY"]
    ///     ?? throw new InvalidOperationException("Set ALSOASKED_WEBHOOK_SIGNING_KEY.");
    /// var app = builder.Build();
    ///
    /// // Deliveries reach 250 MB: raise Kestrel's 30,000,000-byte limit here and keep VerifyAsync's 1 GiB cap, or valid events get a 413.
    /// app.MapPost(
    ///     "/webhooks/alsoasked",
    ///     [RequestSizeLimit(1_073_741_824)]
    ///     async (
    ///         HttpContext context,
    ///         AlsoAskedClient client,
    ///         Channel&lt;string&gt; searchIds,
    ///         SearchesThisAppMade searches,
    ///         ILogger&lt;Program&gt; logger
    ///     ) =&gt;
    ///     {
    ///         try
    ///         {
    ///             var webhookEvent = await Webhooks.VerifyAsync(
    ///                 context.Request.Body,
    ///                 context.Request.Headers,
    ///                 signingKey,
    ///                 cancellationToken: context.RequestAborted
    ///             );
    ///
    ///             // One key signs live and sandbox events: ignore the other environment's. A v1 body has
    ///             // no environment; accept it only for a search this app made.
    ///             var ours = webhookEvent.Environment is null
    ///                 ? searches.Contains(webhookEvent.Search.Id)
    ///                 : webhookEvent.Environment == client.Environment;
    ///             if (!ours)
    ///                 return Results.NoContent();
    ///
    ///             // Queue the search ID, never the raw request, and answer within 30 seconds.
    ///             await searchIds.Writer.WriteAsync(webhookEvent.Search.Id, context.RequestAborted);
    ///             logger.LogInformation("Queued search {SearchId}", webhookEvent.Search.Id);
    ///             return Results.NoContent();
    ///         }
    ///         catch (WebhookVerificationException e)
    ///         {
    ///             logger.LogWarning("Webhook not verified: {Reason}", e.Reason);
    ///             return Results.Unauthorized();
    ///         }
    ///         catch (WebhookMalformedBodyException e)
    ///         {
    ///             // A retry rebuilds the same body, so answer 2xx.
    ///             logger.LogError(e, "Webhook body unusable");
    ///             return Results.NoContent();
    ///         }
    ///         catch (WebhookBodyTooLargeException e)
    ///         {
    ///             logger.LogError(e, "Webhook body over {MaxBodyBytes} bytes", e.MaxBodyBytes);
    ///             return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    ///         }
    ///     }
    /// );
    ///
    /// app.Run();
    ///
    /// // Stands in for the app's own record of the searches it started.
    /// internal sealed class SearchesThisAppMade
    /// {
    ///     private readonly ConcurrentDictionary&lt;string, bool&gt; _ids = new(StringComparer.Ordinal);
    ///
    ///     public void Add(string searchId) =&gt; _ids[searchId] = true;
    ///
    ///     public bool Contains(string searchId) =&gt; _ids.ContainsKey(searchId);
    /// }
    /// </code>
    /// </example>
    /// <param name="body">The request body. It is read to the end, not closed.</param>
    /// <param name="headers">
    /// The request headers, one value each; names are matched case-insensitively.
    /// </param>
    /// <param name="signingKey">
    /// The webhook signing key, usually from <c>ALSOASKED_WEBHOOK_SIGNING_KEY</c>. It never appears in any message.
    /// </param>
    /// <param name="maxBodyBytes">
    /// The most bytes to read before throwing <see cref="WebhookBodyTooLargeException"/>; 1 GiB by default, so leave it
    /// unless you have a reason: a cap below your largest body makes valid events fail with
    /// <see cref="WebhookBodyTooLargeException"/> and a 413, and AlsoAsked then retries them for about 45 minutes. The
    /// body is held in one buffer, so a value above 2,147,483,591 bytes (the longest array) is an
    /// <see cref="InvalidArgumentException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The event.</returns>
    /// <exception cref="ConfigurationException">
    /// The signing key is empty, or starts or ends with a space or a character outside printable ASCII.
    /// </exception>
    /// <exception cref="WebhookVerificationException">The request isn't an authentic, recent AlsoAsked event.</exception>
    /// <exception cref="WebhookMalformedBodyException">The body is authentic but unusable.</exception>
    /// <exception cref="WebhookBodyTooLargeException">The body is longer than <paramref name="maxBodyBytes"/>.</exception>
    /// <exception cref="InvalidArgumentException"><paramref name="maxBodyBytes"/> is negative or above 2,147,483,591.</exception>
    [SuppressMessage(
        "ApiDesign",
        "RS0026:Do not add multiple public overloads with optional parameters",
        Justification = "The overloads differ in the required headers parameter, so the optional ones never decide "
            + "between them (review)."
    )]
    public static async Task<WebhookEvent> VerifyAsync(
        Stream body,
        IEnumerable<KeyValuePair<string, string>> headers,
        string signingKey,
        long maxBodyBytes = Defaults.WebhookMaxBodyBytes,
        CancellationToken cancellationToken = default
    )
    {
        return await VerifyStreamAsync(
                body,
                HeaderLookup(headers),
                signingKey,
                maxBodyBytes,
                DefaultNow,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private static readonly AsyncLocal<Func<double>?> ClockOverride = new();

    internal static IDisposable WithClock(Func<double> now)
    {
        var previous = ClockOverride.Value;
        ClockOverride.Value = now;
        return new ClockScope(previous);
    }

    [SuppressMessage(
        "ApiDesign",
        "RS0030:Do not use banned APIs",
        Justification = "This is the real implementation of the webhook clock seam."
    )]
    private static double DefaultNow() =>
        ClockOverride.Value?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d;

    private sealed class ClockScope(Func<double>? previous) : IDisposable
    {
        public void Dispose() => ClockOverride.Value = previous;
    }

    internal static Func<string, string?> HeaderLookup<TValues>(
        IEnumerable<KeyValuePair<string, TValues>> headers
    )
        where TValues : IEnumerable<string?>
    {
        if (headers is null)
        {
            throw Arguments.Invalid(nameof(headers), "headers must be the request headers.");
        }

        return name =>
        {
            foreach (var pair in headers)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (pair.Value is null)
                    {
                        return null;
                    }

                    foreach (var value in pair.Value)
                    {
                        return value is null ? null : FirstElement(value);
                    }

                    return null;
                }
            }

            return null;
        };
    }

    internal static Func<string, string?> HeaderLookup(
        IEnumerable<KeyValuePair<string, string>> headers
    )
    {
        if (headers is null)
        {
            throw Arguments.Invalid(nameof(headers), "headers must be the request headers.");
        }

        return name =>
        {
            foreach (var pair in headers)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value is null ? null : FirstElement(pair.Value);
                }
            }

            return null;
        };
    }

    // The first element, trimmed; an empty result counts as a missing header.
    private static string FirstElement(string value)
    {
        var comma = value.IndexOf(',');
        var first = comma < 0 ? value : value.Substring(0, comma);
        return first.Trim(' ', '\t');
    }

    private static WebhookVerificationException Reject(string reason, string message) =>
        new(message, reason);

    // Verifies and parses a body; now reads the clock in seconds since the epoch.
    internal static WebhookEvent VerifyCore(
        ReadOnlySpan<byte> rawBody,
        Func<string, string?> header,
        string signingKey,
        Func<double> now
    )
    {
        Signing.ValidateSigningKey(signingKey);
        var timestamp = header(Signing.TimestampHeader);
        var signature = header(Signing.SignatureHeader);
        if (string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(signature))
        {
            throw Reject(
                WebhookVerificationReason.MissingHeader,
                "The webhook signature or timestamp header is missing."
            );
        }

        if (!IsTimestamp(timestamp!))
        {
            throw Reject(
                WebhookVerificationReason.InvalidTimestamp,
                "The webhook timestamp header isn't 1 to 12 ASCII digits."
            );
        }

        if (!IsHex96(signature!))
        {
            throw Reject(
                WebhookVerificationReason.InvalidSignatureFormat,
                "The webhook signature header isn't 96 hexadecimal characters."
            );
        }

        if (!Signing.Matches(rawBody, signingKey, timestamp!, signature!))
        {
            throw Reject(
                WebhookVerificationReason.SignatureMismatch,
                IsHex96(signingKey)
                    ? "The webhook signature doesn't match the body. The usual cause is a body that was parsed and serialised again: verify the raw request body."
                    : "The webhook signature doesn't match the body, and the signing key doesn't look like a webhook signing key (96 hex characters); this looks like an API key."
            );
        }

        var age = Math.Abs(
            now() - double.Parse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture)
        );
        if (age > Defaults.WebhookToleranceSeconds)
        {
            throw Reject(
                WebhookVerificationReason.TimestampOutsideTolerance,
                "The webhook is authentic but its timestamp is more than 300 seconds old or ahead."
            );
        }

        try
        {
            return WebhookDecode.Decode(rawBody);
        }
        catch (DecodeException error)
        {
            throw new WebhookMalformedBodyException(
                "The webhook body is authentic but empty, not a JSON object or can't be decoded.",
                error
            );
        }
    }

    internal static async Task<WebhookEvent> VerifyStreamAsync(
        Stream body,
        Func<string, string?> header,
        string signingKey,
        long maxBodyBytes,
        Func<double> now,
        CancellationToken cancellationToken
    )
    {
        if (body is null)
        {
            throw Arguments.Invalid(nameof(body), "body must be the request body stream.");
        }

        Signing.ValidateSigningKey(signingKey);
        if (maxBodyBytes is < 0 or > LongestBuffer)
        {
            throw Arguments.Invalid(
                nameof(maxBodyBytes),
                "maxBodyBytes must be from zero to 2,147,483,591, the longest body that can be buffered."
            );
        }

        // A stream that knows its length gets a buffer of that size, so the doubling growth can't take twice the body.
        var known = body.CanSeek ? body.Length - body.Position : 0;
        using var buffer = new MemoryStream(known > 0 && known <= maxBodyBytes ? (int)known : 0);
        var chunk = new byte[81_920];
        long total = 0;
        while (true)
        {
            var read = await body.ReadAsync(chunk, 0, chunk.Length, cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBodyBytes)
            {
                throw new WebhookBodyTooLargeException(
                    $"The webhook body is larger than {maxBodyBytes.ToString(CultureInfo.InvariantCulture)} bytes.",
                    maxBodyBytes
                );
            }

            buffer.Write(chunk, 0, read);
        }

        return VerifyCore(
            buffer.GetBuffer().AsSpan(0, (int)buffer.Length),
            header,
            signingKey,
            now
        );
    }

    private static bool IsTimestamp(string value)
    {
        if (value.Length is 0 or > 12)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsHex96(string value)
    {
        if (value.Length != 96)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!(character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
            {
                return false;
            }
        }

        return true;
    }
}
