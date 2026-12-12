using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Text from the server that quotes the client's own API key reaches no message or excerpt with it.</summary>
public sealed class ServerTextTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private static async Task<Exception> FailWithAsync(HttpResponseMessage response)
    {
        var handler = new StubHandler(_ => response);
        using var client = TestClients.Create(handler);
        return await Assert.ThrowsAnyAsync<Exception>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ATypedMessageThatEchoesTheKeyIsRedacted()
    {
        var error = await FailWithAsync(
            TestClients.Json(
                HttpStatusCode.Forbidden,
                $$"""{"status":"invalid_api_key","message":"Invalid API key {{TestClients.ApiKey}}."}"""
            )
        );

        var typed = Assert.IsType<AuthenticationException>(error);
        Assert.StartsWith("Invalid API key [redacted].", typed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestClients.ApiKey, typed.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUntypedMessageAndAnHtmlExcerptThatQuoteTheKeyAreRedacted()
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

        Assert.Contains("blocked [redacted]", json.Message, StringComparison.Ordinal);
        var excerpt = Assert.IsType<ApiException>(html).BodyExcerpt;
        Assert.Contains("X-Api-Key: [redacted]", excerpt, StringComparison.Ordinal);
        foreach (var form in new[] { json.ToString(), html.ToString(), excerpt })
        {
            Assert.DoesNotContain(TestClients.ApiKey, form, StringComparison.Ordinal);
        }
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
    public async Task AKeyInARedirectLocationIsRedacted()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.TryAddWithoutValidation(
            "Location",
            "https://elsewhere.example/?k=" + TestClients.ApiKey
        );

        var error = Assert.IsType<UnexpectedResponseException>(await FailWithAsync(response));

        Assert.Contains("?k=[redacted]", error.Message, StringComparison.Ordinal);
        Assert.Contains("?k=[redacted]", error.Location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExcerptOfABodyOfRepeatedKeysLeavesNoPartOfTheKey()
    {
        var body = "12345" + string.Concat(Enumerable.Repeat(TestClients.ApiKey, 60));

        var error = await FailWithAsync(
            TestClients.Bytes(HttpStatusCode.BadGateway, Encoding.UTF8.GetBytes(body), null)
        );

        var excerpt = Assert.IsType<ApiException>(error).BodyExcerpt!;
        Assert.StartsWith("12345[redacted]", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "SECRET",
            excerpt.Replace("[redacted]", "", StringComparison.Ordinal),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("aa-sandbox", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AShortKeyDoesNotMangleTheSdksOwnMessageText()
    {
        var handler = new StubHandler(
            (_, _) => throw new HttpRequestException("Connection reset.")
        );
        using var client = new AlsoAskedClient(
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
}
