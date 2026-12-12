using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
#if !NET6_0_OR_GREATER
using System.Collections;
#endif

namespace AlsoAsked.Internal.Http;

/// <summary>Sends attempts through an <see cref="HttpClient"/>, enforcing the time to headers.</summary>
internal sealed class HttpClientTransport : IAttemptTransport
{
    private readonly HttpClient client;

#if !NET6_0_OR_GREATER
    // .NET 6 and later expose the unparsed values as HttpHeaders.NonValidated; the netstandard2.0 build reads it when
    // the runtime has it, and falls back to the parsed values where it doesn't (.NET Framework).
    private static readonly System.Reflection.PropertyInfo? NonValidatedProperty =
        typeof(HttpHeaders).GetProperty("NonValidated");

    // The Key and Value properties of NonValidated's item type, looked up once. A trimmed app can lose these members;
    // it then reads the parsed values below, which is the .NET Framework path.
    private static System.Reflection.PropertyInfo[]? itemProperties;
#endif

    internal HttpClientTransport(HttpClient client) => this.client = client;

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
            );
        }
        catch
        {
            response.Dispose();
            throw;
        }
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

    // The values as received: the typed headers re-format a date, so an obsolete Retry-After form would read as a valid one.
    private static void AddRawHeaders(List<KeyValuePair<string, string>> pairs, HttpHeaders headers)
    {
#if NET6_0_OR_GREATER
        foreach (var header in headers.NonValidated)
        {
            pairs.Add(new KeyValuePair<string, string>(header.Key, header.Value.ToString()));
        }
#else
        if (NonValidatedProperty?.GetValue(headers) is IEnumerable raw)
        {
            foreach (var item in raw)
            {
                var type = item.GetType();
                var properties = itemProperties ??= new[]
                {
                    type.GetProperty("Key")!,
                    type.GetProperty("Value")!,
                };
                var key = (string)properties[0].GetValue(item)!;
                var value = properties[1].GetValue(item)!.ToString();
                pairs.Add(new KeyValuePair<string, string>(key, value ?? string.Empty));
            }

            return;
        }

        foreach (var header in headers)
        {
            pairs.Add(
                new KeyValuePair<string, string>(header.Key, string.Join(", ", header.Value))
            );
        }
#endif
    }
}
