using System;
using System.Linq;
using AlsoAsked.Internal.Errors;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The SDK's one table of typed API errors agrees with <c>contract/errors.json</c>.</summary>
public sealed class ErrorTypesTests
{
    private static readonly Reply Bad = new(400, [], [], DateTimeOffset.MinValue);

    private static System.Text.Json.Nodes.JsonNode Errors()
    {
        Assert.SkipUnless(
            Corpus.Present,
            "The conformance directory is empty; run `git submodule update --init`."
        );
        return JsonUtil.ReadFile(
            System.IO.Path.Combine(Corpus.ConformanceDir, "contract", "errors.json")
        )!;
    }

    [Fact]
    public void TheTableHasEveryTypeOfTheContractAndNoOther()
    {
        var wire = Errors()
            .At("types")
            .Entries()
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal);

        Assert.Equal(wire, ErrorTypes.All.Select(type => type.Wire).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EachTypeBuildsTheClassTheContractNames()
    {
        var reply = Bad;
        foreach (var (wire, name) in Errors().At("types").Entries())
        {
            var error = ErrorTypes.Find(wire)!.Create("message", reply, TypedBody.None);

            Assert.Equal(name.Str(), Normaliser.ErrorClass(error));
        }
    }

    [Fact]
    public void ARetryableTypeIsOneTheContractCallsRetryable()
    {
        var classes = Errors().At("classes").Items();
        var retryable = classes
            .Where(item => item.At("retryable").Bool() == true)
            .Select(item => item.At("name").Str())
            .ToList();
        var reply = Bad;

        foreach (var type in ErrorTypes.All)
        {
            var name = Normaliser.ErrorClass(type.Create("message", reply, TypedBody.None));
            Assert.Equal(retryable.Contains(name), type.Retryable);
        }
    }

    [Fact]
    public void OnlyTheTypesThatProveNoSearchAreMarked()
    {
        // CONTRACT.md, "Retries, timeouts and deadlines": only the app's typed 400 invalid_body, 402 insufficient_credits and 422 responses.
        string[] expected =
        [
            "idempotency_key_mismatch",
            "insufficient_credits",
            "invalid_body",
            "validation",
        ];

        Assert.Equal(
            expected,
            ErrorTypes
                .All.Where(type => type.ProvesNoSearch)
                .Select(type => type.Wire)
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void AnUnknownOrMissingTypeIsNotInTheTable()
    {
        Assert.Null(ErrorTypes.Find(null));
        Assert.Null(ErrorTypes.Find("idempotency_key_in_progress"));
    }
}
