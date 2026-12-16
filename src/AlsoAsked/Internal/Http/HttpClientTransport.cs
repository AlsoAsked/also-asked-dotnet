using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Internal.Http;

/// <summary>Sends attempts through an <see cref="HttpClient"/>, enforcing the time to headers.</summary>
internal sealed class HttpClientTransport : IAttemptTransport
{
    private readonly HttpClient client;
    private readonly bool sharedClient;

#if !NET6_0_OR_GREATER
    // .NET 6 and later expose the unparsed values as HttpHeaders.NonValidated; the netstandard2.0 build reads it when
    // the runtime has it, and falls back to the parsed values where it doesn't (.NET Framework).
    private static readonly System.Reflection.PropertyInfo? NonValidatedProperty =
        typeof(HttpHeaders).GetProperty("NonValidated");
#endif

    // The Key and Value properties of an item type, looked up once per type; null for a type that lacks them (a
    // trimmed app can lose these members).
    private static readonly ConcurrentDictionary<
        Type,
        System.Reflection.PropertyInfo[]?
    > ItemProperties = new();

    internal HttpClientTransport(HttpClient client, bool sharedClient = false)
    {
        this.client = client;
        this.sharedClient = sharedClient;
    }

    public async Task<TransportResponse> SendAsync(
        TransportRequest request,
        double timeToHeaders,
        CancellationToken cancellationToken
    )
    {
        using var message = BuildMessage(request);
        using var headerLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        headerLimit.CancelAfter(
            TimeSpan.FromMilliseconds(Math.Min(timeToHeaders, int.MaxValue - 1d))
        );
        HttpResponseMessage response;
        try
        {
            response = await client
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, headerLimit.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            // Our own limit, or the injected client's Timeout: either way, no response arrived in time.
            throw new TimeoutException("The response headers didn't arrive in time.", error);
        }

        try
        {
            // A handler on .NET Framework may return a response with no content, which is an empty body.
            Stream stream;
            if (response.Content is null)
            {
                stream = Stream.Null;
            }
            else
            {
#if NET5_0_OR_GREATER
                stream = await response
                    .Content.ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
#else
                stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#endif
            }
            var sent = request.Uri;
            var final = response.RequestMessage?.RequestUri;
            var redirected = final is not null && !final.Equals(sent);
            return new TransportResponse(
                (int)response.StatusCode,
                HeaderPairs(response),
                stream,
                redirected ? final : null,
                response
            )
            {
                Decompressed = IsDecompressed(response, stream),
            };
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private bool IsDecompressed(HttpResponseMessage response, Stream stream)
    {
        var content = response.Content?.GetType().Name ?? string.Empty;
        if (content.IndexOf("DecompressedContent", StringComparison.Ordinal) >= 0)
        {
            return true;
        }

        var body = stream.GetType().Name;
        if (body is "GZipStream" or "DeflateStream" or "BrotliStream")
        {
            return true;
        }

        // Some handlers (notably .NET Framework) decompress inside the transport and remove the compressed length.
        return sharedClient
            && response.Content is not null
            && response.Content.Headers.ContentLength is null
            && response.Headers.TransferEncodingChunked != true
            && (int)response.StatusCode is not (204 or 304);
    }

    private static HttpRequestMessage BuildMessage(TransportRequest request)
    {
        var message = new HttpRequestMessage(request.Method, request.Uri);
        string? contentType = null;
        foreach (var pair in request.Headers)
        {
            if (string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = pair.Value;
                continue;
            }

            message.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
        }

        if (request.Body is not null)
        {
            var content = new ByteArrayContent(request.Body);
            content.Headers.ContentType = new MediaTypeHeaderValue(
                contentType ?? "application/json"
            );
            message.Content = content;
        }

        return message;
    }

    private static List<KeyValuePair<string, string>> HeaderPairs(HttpResponseMessage response)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        AddRawHeaders(pairs, response.Headers);
        if (response.Content is not null)
        {
            AddRawHeaders(pairs, response.Content.Headers);
        }

        return pairs;
    }

    // The values as received, one pair per value, so a repeated header stays repeated (and counts as missing): the
    // typed headers re-format a date, so an obsolete Retry-After form would read as a valid one.
    private static void AddRawHeaders(List<KeyValuePair<string, string>> pairs, HttpHeaders headers)
    {
#if NET6_0_OR_GREATER
        foreach (var header in headers.NonValidated)
        {
            foreach (var value in header.Value)
            {
                pairs.Add(new KeyValuePair<string, string>(header.Key, value));
            }
        }
#else
        if (TryAddNonValidated(NonValidatedProperty?.GetValue(headers), pairs))
        {
            return;
        }

        AddParsedHeaders(pairs, headers);
#endif
    }

    /// <summary>Adds the stack's parsed header values, joining a repeated header with a comma and a space.</summary>
    internal static void AddParsedHeaders(
        List<KeyValuePair<string, string>> pairs,
        HttpHeaders headers
    )
    {
        foreach (var header in headers)
        {
            pairs.Add(
                new KeyValuePair<string, string>(header.Key, string.Join(", ", header.Value))
            );
        }
    }

    /// <summary>
    /// Adds the unparsed header values of a <c>NonValidated</c> collection by reflection. Returns false, adding
    /// nothing, when the collection or its item type isn't what it expects, so the caller reads the parsed values.
    /// </summary>
    /// <param name="nonValidated">The value of the <c>HttpHeaders.NonValidated</c> property, or null.</param>
    /// <param name="pairs">Receives the header names and values.</param>
    /// <returns>Whether the collection was read.</returns>
#if NET5_0_OR_GREATER
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:Unrecognized reflection pattern",
        Justification = "A trimmed-away member makes the lookup return null, and the caller then reads the parsed values."
    )]
#else
    [SuppressMessage(
        "Trimming",
        "IL2075:Unrecognized reflection pattern",
        Justification = "A trimmed-away member makes the lookup return null, and the caller then reads the parsed values."
    )]
#endif
    internal static bool TryAddNonValidated(
        object? nonValidated,
        List<KeyValuePair<string, string>> pairs
    )
    {
        if (nonValidated is not IEnumerable raw)
        {
            return false;
        }

        var found = new List<KeyValuePair<string, string>>();
        foreach (var item in raw)
        {
            var itemType = item.GetType();
            if (!ItemProperties.TryGetValue(itemType, out var properties))
            {
                properties =
                    item.GetType().GetProperty("Key") is { } key
                    && item.GetType().GetProperty("Value") is { } value
                        ? [key, value]
                        : null;
                ItemProperties[itemType] = properties;
            }

            if (properties is null)
            {
                return false;
            }

            var name = properties[0].GetValue(item) as string;
            if (name is null)
            {
                return false;
            }

            var given = properties[1].GetValue(item);
            if (given is IEnumerable<string> values)
            {
                found.AddRange(
                    values.Select(single => new KeyValuePair<string, string>(name, single))
                );
            }
            else
            {
                found.Add(
                    new KeyValuePair<string, string>(name, given?.ToString() ?? string.Empty)
                );
            }
        }

        pairs.AddRange(found);
        return true;
    }
}
