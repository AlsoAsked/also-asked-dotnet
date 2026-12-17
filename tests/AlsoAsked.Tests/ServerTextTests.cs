using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Server-supplied text and headers return as received; transport causes are still scrubbed in ToString.</summary>
public sealed class ServerTextTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private static async Task<Exception> FailWithAsync(HttpResponseMessage response)
    {
        var handler = new StubHandler(_ => response);
        var client = TestClients.Create(handler);
        return await Assert.ThrowsAnyAsync<Exception>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task ATypedMessageThatEchoesTheKeyIsReturnedAsReceived()
    {
        var error = await FailWithAsync(
            TestClients.Json(
                HttpStatusCode.Forbidden,
                $$"""{"status":"invalid_api_key","message":"Invalid API key {{TestClients.ApiKey}}."}"""
            )
        );

        var typed = Assert.IsType<AuthenticationException>(error);
        Assert.StartsWith(
            "Invalid API key " + TestClients.ApiKey + ".",
            typed.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(TestClients.ApiKey, typed.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUntypedMessageAndAnHtmlExcerptThatQuoteTheKeyAreReturnedAsReceived()
    {
        var json = await FailWithAsync(
            TestClients.Json(
                HttpStatusCode.Forbidden,
                $$"""{"message":"blocked {{TestClients.ApiKey}}"}"""
            )
        );
        var html = await FailWithAsync(
            TestClients.Bytes(
                HttpStatusCode.BadGateway,
                Encoding.UTF8.GetBytes(
                    $"<html><body>Bad gateway for X-Api-Key: {TestClients.ApiKey}</body></html>"
                ),
                null
            )
        );

        Assert.Contains("blocked " + TestClients.ApiKey, json.Message, StringComparison.Ordinal);
        var excerpt = Assert.IsType<ApiException>(html).BodyExcerpt;
        Assert.Contains("X-Api-Key: " + TestClients.ApiKey, excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain(TestClients.ApiKey, json.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(TestClients.ApiKey, html.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlainBodyIsLeftAsItIs()
    {
        var error = await FailWithAsync(
            TestClients.Bytes(
                HttpStatusCode.BadGateway,
                "<html>Bad gateway</html>"u8.ToArray(),
                null
            )
        );

        Assert.Equal("<html>Bad gateway</html>", Assert.IsType<ApiException>(error).BodyExcerpt);
    }

    [Fact]
    public async Task ALeadingUtf8BomStaysInTheBodyExcerpt()
    {
        var response = new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new ByteArrayContent([
                0xEF,
                0xBB,
                0xBF,
                (byte)'b',
                (byte)'l',
                (byte)'o',
                (byte)'c',
                (byte)'k',
                (byte)'e',
                (byte)'d',
            ]),
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            "text/plain"
        );

        var error = Assert.IsType<ApiException>(await FailWithAsync(response));

        Assert.Equal("\uFEFFblocked", error.BodyExcerpt);
        Assert.StartsWith(
            "The AlsoAsked API returned 500 with a text/plain body.",
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AKeyInARedirectLocationIsReturnedAsReceived()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.TryAddWithoutValidation(
            "Location",
            "https://elsewhere.example/?k=" + TestClients.ApiKey
        );

        var error = Assert.IsType<UnexpectedResponseException>(await FailWithAsync(response));

        Assert.Contains("?k=" + TestClients.ApiKey, error.Message, StringComparison.Ordinal);
        Assert.Contains("?k=" + TestClients.ApiKey, error.Location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExcerptOfABodyOfRepeatedKeysIsReturnedAsReceived()
    {
        var body = "12345" + string.Concat(Enumerable.Repeat(TestClients.ApiKey, 60));

        var error = await FailWithAsync(
            TestClients.Bytes(HttpStatusCode.BadGateway, Encoding.UTF8.GetBytes(body), null)
        );

        var excerpt = Assert.IsType<ApiException>(error).BodyExcerpt!;
        Assert.StartsWith("12345" + TestClients.ApiKey, excerpt, StringComparison.Ordinal);
        Assert.True(excerpt.Length <= 500);
    }

    [Fact]
    public async Task AShortKeyDoesNotMangleTheSdksOwnMessageText()
    {
        var handler = new StubHandler(
            (_, _) => throw new HttpRequestException("Connection reset.")
        );
        var client = new AlsoAskedClient(
            "k",
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri("https://api.example.test/v1.1"),
                MaxRetries = 0,
                HttpClient = new HttpClient(handler, disposeHandler: false)
                {
                    Timeout = System.Threading.Timeout.InfiniteTimeSpan,
                },
            }
        );

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            client.PerformSearchAsync(
                ["beans"],
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Contains(
            "PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = \"",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("[redacted]", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerExceptionThatQuotesTheKeyIsRedactedInTheToStringOfTheChain()
    {
        var handler = new StubHandler(
            (_, _) =>
                throw new HttpRequestException(
                    "reset while sending;X-Api-Key=" + TestClients.ApiKey + ";"
                )
        );
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<ApiConnectionException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.DoesNotContain(TestClients.ApiKey, error.ToString(), StringComparison.Ordinal);
        Assert.Contains("X-Api-Key=[redacted];", error.ToString(), StringComparison.Ordinal);
        // The checked .NET form is ToString() (CONTRACT.md, "Configuration and secrets"): it is redacted above,
        // cause chain included. A caller-supplied cause is the caller's own exception, so reading its own Message
        // directly returns what the caller put there; the SDK doesn't rewrite it.
        Assert.Contains(
            TestClients.ApiKey,
            error.InnerException!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFieldErrorTheAllowHeaderAndTheTypeAreReturnedAsReceived()
    {
        var key = TestClients.ApiKey;
        var validation = await FailWithAsync(
            TestClients.Json(
                (HttpStatusCode)422,
                $$"""{"status":"validation","message":"bad","errors":[{"field":"{{key}}","message":"no {{key}}"}]}"""
            )
        );
        var allowed = new HttpResponseMessage(HttpStatusCode.MethodNotAllowed)
        {
            Content = new StringContent(
                """{"status":"method_not_allowed","message":"no"}""",
                Encoding.UTF8,
                "application/json"
            ),
        };
        allowed.Content.Headers.TryAddWithoutValidation("Allow", "GET, " + key);
        var notAllowed = await FailWithAsync(allowed);
        var typed = await FailWithAsync(
            TestClients.Json(HttpStatusCode.Forbidden, $$"""{"status":"{{key}}","message":"x"}""")
        );

        var field = Assert.Single(Assert.IsType<ValidationException>(validation).FieldErrors);
        Assert.Equal(key, field.Field);
        Assert.Equal("no " + key, field.Message);
        Assert.Equal("GET, " + key, Assert.IsType<MethodNotAllowedException>(notAllowed).Allow);
        Assert.Equal(key, Assert.IsType<ApiException>(typed).ErrorType);
    }

    [Theory]
    [InlineData("""{"status":502}""", "unknown", "unknown")]
    [InlineData(
        """{"status":502,"error_code":{"bad":true},"ray_id":["not","a","string"]}""",
        "unknown",
        "unknown"
    )]
    [InlineData("""{"status":502,"error_code":true,"ray_id":12345}""", "unknown", "unknown")]
    [InlineData("""{"status":502,"error_code":null,"ray_id":""}""", "unknown", "unknown")]
    [InlineData("""{"status":502,"error_code":123,"ray_id":""}""", "123", "unknown")]
    public async Task ACloudflareBodyWithMalformedCodeAndRayUsesUnknown(
        string body,
        string code,
        string ray
    )
    {
        var error = await FailWithAsync(TestClients.Json(HttpStatusCode.BadGateway, body));

        Assert.StartsWith(
            $"Cloudflare returned error {code} (502). Ray ID {ray}.",
            Assert.IsType<ApiException>(error).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ACloudflareBodyWithAStringErrorCodeNamesIt()
    {
        var error = await FailWithAsync(
            TestClients.Json(
                HttpStatusCode.InternalServerError,
                """{"status":500,"error_code":"1033"}"""
            )
        );

        Assert.Contains(
            "Cloudflare returned error 1033 (500).",
            error.Message,
            StringComparison.Ordinal
        );
    }
}
