using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Server-supplied response text and headers return as received for every API key, short ones included.</summary>
public sealed class RedactionTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    public static TheoryData<string> Keys() => [TestClients.ApiKey, "1", "a"];

    private static string Token(string key) => "Z" + key + "Z";

    private static AlsoAskedClient Client(HttpMessageHandler handler, string key) =>
        new(
            key,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(TestClients.BaseUrl),
                MaxRetries = 0,
                HttpClient = new HttpClient(handler, disposeHandler: false)
                {
                    Timeout = System.Threading.Timeout.InfiniteTimeSpan,
                },
            }
        );

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task SuccessfulResponsesAreNeverRewritten(string key)
    {
        var z = Token(key);
        var body =
            "{\"id\":\""
            + z
            + "\",\"language\":\"en\",\"status\":\"success\",\"created_at\":\"2026-12-01T12:00:00Z\",\"updated_at\":\"2026-12-01T12:00:00Z\",\"queries\":[{\"term\":\""
            + z
            + "\",\"status\":\"success\",\"results\":[{\"question\":\""
            + z
            + "\",\"position\":[1]}]}]}";
        var response = TestClients.Json(
            HttpStatusCode.OK,
            body,
            ("X-Request-Id", z),
            ("CF-Ray", z),
            ("X-AlsoAsked-Credits", "110")
        );
        var client = Client(new StubHandler(_ => response), key);

        var search = await client.GetSearchAsync(
            SearchId,
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal(z, search.Id);
        var query = Assert.Single(search.Queries);
        Assert.Equal(z, query.Term);
        Assert.Equal(z, Assert.Single(query.Results).Question);
        Assert.NotNull(search.Meta);
        Assert.Equal(z, search.Meta!.RequestId);
        Assert.Equal(z, search.Meta.RayId);
        Assert.Equal(110, search.Meta.Credits);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task ValidationFieldErrorsAndTheMessageAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var response = TestClients.Json(
            (HttpStatusCode)422,
            "{\"status\":\"validation\",\"message\":\""
                + z
                + "\",\"errors\":[{\"field\":\""
                + z
                + "\",\"message\":\""
                + z
                + "\"}]}"
        );
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.StartsWith(Token(key), error.Message, StringComparison.Ordinal);
        var fieldError = Assert.Single(error.FieldErrors);
        Assert.Equal(Token(key), fieldError.Field);
        Assert.Equal(Token(key), fieldError.Message);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task AllowAndTheErrorMessageAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var response = new HttpResponseMessage(HttpStatusCode.MethodNotAllowed)
        {
            Content = new StringContent(
                "{\"status\":\"method_not_allowed\",\"message\":\"" + z + "\"}",
                Encoding.UTF8,
                "application/json"
            ),
        };
        response.Content.Headers.TryAddWithoutValidation("Allow", z);
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<MethodNotAllowedException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Token(key), error.Allow);
        Assert.StartsWith(Token(key), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task ErrorTypeAndTheMessageAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var response = TestClients.Json(
            HttpStatusCode.BadRequest,
            "{\"status\":\"" + z + "\",\"message\":\"" + z + "\"}"
        );
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Token(key), error.ErrorType);
        Assert.StartsWith(Token(key), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task ContentTypeBodyExcerptAndRequestIdsAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var response = new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent(z, Encoding.UTF8),
        };
        response.Content.Headers.Remove("Content-Type");
        response.Content.Headers.TryAddWithoutValidation("Content-Type", z);
        response.Headers.TryAddWithoutValidation("X-Request-Id", z);
        response.Headers.TryAddWithoutValidation("CF-Ray", z);
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Token(key), error.ContentType);
        Assert.Equal(Token(key), error.BodyExcerpt);
        Assert.Equal(Token(key), Assert.Single(error.RequestIds));
        Assert.Equal(Token(key), Assert.Single(error.RayIds));
        Assert.Equal(Token(key), error.RequestId);
        Assert.Equal(Token(key), error.RayId);
        Assert.Contains(Token(key), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task RedirectLocationAndTheMessageAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.TryAddWithoutValidation("Location", z);
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Token(key), error.Location);
        Assert.Contains(Token(key), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task AnUnreadableEncodingNameAndDecodeCauseAreReturnedAsReceived(string key)
    {
        var z = Token(key);
        var encoded = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"id\":\"ok\"}", Encoding.UTF8),
        };
        encoded.Content.Headers.TryAddWithoutValidation("Content-Encoding", z);
        var encodedClient = Client(new StubHandler(_ => encoded), key);
        {
            var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
                encodedClient.GetSearchAsync(
                    SearchId,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            );

            Assert.Contains(Token(key), error.Message, StringComparison.Ordinal);
        }

        var duplicate = TestClients.Json(
            HttpStatusCode.OK,
            "{\"id\":\"ok\",\"" + z + "\":1,\"" + z + "\":2}"
        );
        var duplicateClient = Client(new StubHandler(_ => duplicate), key);
        {
            var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
                duplicateClient.GetSearchAsync(
                    SearchId,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            );

            Assert.NotNull(error.InnerException);
            Assert.Contains(Token(key), error.BodyExcerpt, StringComparison.Ordinal);
        }

        var malformed = TestClients.Json(HttpStatusCode.OK, "{\"id\":\"" + z + "\",");
        var malformedClient = Client(new StubHandler(_ => malformed), key);
        {
            var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
                malformedClient.GetSearchAsync(
                    SearchId,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            );

            Assert.NotNull(error.InnerException);
            Assert.Contains(Token(key), error.BodyExcerpt, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task ErrorMetadataFromASuccessfulResponseIsReturnedAsReceived(string key)
    {
        var z = Token(key);
        var deleted = TestClients.RunningSearchJson.Replace(
            "\"deleted\":false",
            "\"deleted\":true",
            StringComparison.Ordinal
        );
        var response = TestClients.Json(
            HttpStatusCode.OK,
            deleted,
            ("X-Request-Id", z),
            ("CF-Ray", z)
        );
        var client = Client(new StubHandler(_ => response), key);

        var error = await Assert.ThrowsAsync<SearchDeletedException>(() =>
            client.WaitForSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Token(key), error.RequestId);
        Assert.Equal(Token(key), error.RayId);
    }
}
