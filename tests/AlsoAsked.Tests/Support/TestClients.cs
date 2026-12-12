using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using AlsoAsked.Testing;

namespace AlsoAsked.Tests.Support;

/// <summary>Builds clients over stub handlers and the canned responses their tests need.</summary>
internal static class TestClients
{
    /// <summary>An API key that is easy to find in any text.</summary>
    internal const string ApiKey = "aa-sandbox-SECRETKEYMARKER000000000000000000000";

    internal const string BaseUrl = "https://api.example.test/v1.1";

    internal static string SearchJson =>
        Encoding.UTF8.GetString(WebhookSigner.SampleBody.ToArray());

    /// <summary>A search that is still running: no queries, so it isn't complete.</summary>
    internal const string RunningSearchJson =
        """{"id":"k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg","status":"running","deleted":false,"created_at":"2026-12-01T12:00:00+00:00","updated_at":"2026-12-01T12:00:00+00:00"}""";

    internal static AlsoAskedClient Create(
        HttpMessageHandler handler,
        int maxRetries = 0,
        TimeSpan? requestTimeout = null
    ) =>
        new(
            ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(BaseUrl),
                MaxRetries = maxRetries,
                RequestTimeout = requestTimeout,
                HttpClient = new HttpClient(handler, disposeHandler: false)
                {
                    Timeout = System.Threading.Timeout.InfiniteTimeSpan,
                },
            }
        );

    internal static HttpResponseMessage Json(
        HttpStatusCode status,
        string body,
        params (string Name, string Value)[] headers
    )
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    internal static HttpResponseMessage Bytes(
        HttpStatusCode status,
        byte[] body,
        string? contentEncoding
    )
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            "application/json"
        );
        if (contentEncoding is not null)
        {
            response.Content.Headers.ContentEncoding.Add(contentEncoding);
        }

        return response;
    }

    internal static byte[] Gzip(string text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }
}
