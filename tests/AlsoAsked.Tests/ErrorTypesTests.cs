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

    private static readonly ApiDetail Detail = new(
        new ErrorContext(null, null, null),
        new RequestHistory([], [], 1, null),
        400,
        null,
        null,
        null
    );

    private static ApiException Build(ErrorType type) =>
        type.Create("message", Detail, Bad, TypedBody.None);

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
        foreach (var (wire, name) in Errors().At("types").Entries())
        {
            var error = Build(ErrorTypes.Find(wire)!);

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

        foreach (var type in ErrorTypes.All)
        {
            var name = Normaliser.ErrorClass(Build(type));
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
                .All.Where(type => type.ProvesNoSearchAt != 0)
                .Select(type => type.Wire)
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal(400, ErrorTypes.Find("invalid_body")!.ProvesNoSearchAt);
        Assert.Equal(402, ErrorTypes.Find("insufficient_credits")!.ProvesNoSearchAt);
        Assert.Equal(422, ErrorTypes.Find("validation")!.ProvesNoSearchAt);
        Assert.Equal(422, ErrorTypes.Find("idempotency_key_mismatch")!.ProvesNoSearchAt);
    }

    [Fact]
    public void AnUnknownOrMissingTypeIsNotInTheTable()
    {
        Assert.Null(ErrorTypes.Find(null));
        Assert.Null(ErrorTypes.Find("idempotency_key_in_progress"));
    }
}
