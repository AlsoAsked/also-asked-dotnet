using System;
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
        using var client = TestClients.Create(handler);
        var token = TestContext.Current.CancellationToken;

        var account = await client.GetAccountAsync(token);
        var page = await client.ListSearchesAsync(1, 10, token);
        var search = await client.GetSearchAsync("k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg", token);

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
        using var scripted = Create(List(Exchange("POST", "/search", 409, conflict)));
        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key, Depth = 2 },
                TimeSpan.FromMilliseconds(100),
                TestContext.Current.CancellationToken
            )
        );

        var first = error.SearchInputs.Options;
        first.IdempotencyKey = "changed";
        first.Depth = 3;

        Assert.NotSame(first, error.SearchInputs.Options);
        Assert.Null(error.SearchInputs.Options.IdempotencyKey);
        Assert.Equal(2, error.SearchInputs.Options.Depth);
    }
}
