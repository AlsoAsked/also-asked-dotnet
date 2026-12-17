using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;
using static AlsoAsked.Tests.Support.ScriptedClient;

namespace AlsoAsked.Tests;

/// <summary>What a caller can do with the values the SDK hands back.</summary>
public sealed class ReturnedValueTests
{
    private const string Key = "5f7c1d62-3a58-4e31-9c0b-1f6a2d8e4b70";

    [Fact]
    public async Task TheMetadataOfAModelIsNotPartOfItsJson()
    {
        var handler = new StubHandler(request =>
            TestClients.Json(
                HttpStatusCode.OK,
                request.Uri.AbsolutePath.EndsWith("/account", StringComparison.Ordinal)
                        ? """{"id":"acc_1"}"""
                    : request.Uri.AbsolutePath.EndsWith("/search", StringComparison.Ordinal)
                        ? """{"results":[],"total":0,"page":1}"""
                    : TestClients.SearchJson,
                ("X-Request-Id", "req_1")
            )
        );
        var client = TestClients.Create(handler);
        var token = TestContext.Current.CancellationToken;

        var account = await client.GetAccountAsync(cancellationToken: token);
        var page = await client.ListSearchesAsync(1, 10, cancellationToken: token);
        var search = await client.GetSearchAsync(
            "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg",
            cancellationToken: token
        );

        Assert.NotNull(account.Meta);
        Assert.NotNull(page.Meta);
        Assert.NotNull(search.Meta);
        foreach (
            var json in new[]
            {
                JsonSerializer.Serialize(account),
                JsonSerializer.Serialize(page),
                JsonSerializer.Serialize(search),
            }
        )
        {
            Assert.DoesNotContain("Meta", json, StringComparison.Ordinal);
            Assert.DoesNotContain("req_1", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheOptionsOfAnUnknownOutcomeAreACopyEachTime()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        var scripted = Create(List(Exchange("POST", "/search", 409, conflict)));
        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key, Depth = 2 },
                new RequestOptions { WaitTimeout = TimeSpan.FromMilliseconds(100) },
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        var first = error.SearchInputs.Options;
        first.IdempotencyKey = "changed";
        first.Depth = 3;

        Assert.NotSame(first, error.SearchInputs.Options);
        Assert.Null(error.SearchInputs.Options.IdempotencyKey);
        Assert.Equal(2, error.SearchInputs.Options.Depth);
    }

    [Fact]
    public async Task TheTermsOfAnUnknownOutcomeCantBeCastAndChanged()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        var scripted = Create(List(Exchange("POST", "/search", 409, conflict)));
        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                new RequestOptions { WaitTimeout = TimeSpan.FromMilliseconds(100) },
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.False(error.SearchInputs.Terms is System.Collections.Generic.List<string>);
        Assert.Throws<NotSupportedException>(() =>
            ((System.Collections.Generic.IList<string>)error.SearchInputs.Terms).Add("changed")
        );
        Assert.Equal(["broad beans"], error.SearchInputs.Terms);
    }

    [Fact]
    public async Task ANullTermIsRejectedAndNothingIsSent()
    {
        var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
        );
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            client.StartSearchAsync(
                ["a", null!],
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("terms", error.Argument);
        Assert.Empty(handler.Requests);
    }

    // Built at run time: an attribute argument can't carry a lone surrogate.
    public static TheoryData<string> UnpairedSurrogateTerms() =>
        [
            "broad beans " + (char)0xD800 + " x",
            "broad beans " + (char)0xDC00 + " x",
            "broad beans " + (char)0xD83D,
            "" + (char)0xDE00 + (char)0xD83D,
        ];

    [Theory]
    [MemberData(nameof(UnpairedSurrogateTerms))]
    public async Task ATermWithAnUnpairedSurrogateIsRejectedAndNothingIsSent(string term)
    {
        var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
        );
        var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            client.StartSearchAsync(
                [term],
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("terms", error.Argument);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ATermWithAValidSurrogatePairIsSentAsItIs()
    {
        var handler = new StubHandler(_ =>
            TestClients.Json(HttpStatusCode.OK, TestClients.SearchJson)
        );
        var client = TestClients.Create(handler);

        await client.StartSearchAsync(
            ["beans \ud83d\ude00"],
            cancellationToken: TestContext.Current.CancellationToken
        );

        using var sent = System.Text.Json.JsonDocument.Parse(handler.Requests.Single().Body);
        Assert.Equal("beans \ud83d\ude00", sent.RootElement.GetProperty("terms")[0].GetString());
    }
}
