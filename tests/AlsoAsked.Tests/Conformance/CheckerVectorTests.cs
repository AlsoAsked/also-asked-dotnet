using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Feeds <c>scenarios/checker-vectors.json</c> to the runner's own checks (CONTRACT.md, "Checker vectors").</summary>
public sealed class CheckerVectorTests
{
    public static TheoryData<string> VectorIds()
    {
        var data = new TheoryData<string>();
        if (!Corpus.Present)
        {
            data.Add("<conformance fixtures missing>");
            return data;
        }

        foreach (var vector in Load().At("vectors").Items())
        {
            data.Add(vector.At("id").Str()!);
        }

        return data;
    }

    private static JsonNode Load() =>
        JsonUtil.ReadFile(
            Path.Combine(Corpus.ConformanceDir, "scenarios", "checker-vectors.json")
        )!;

    /// <summary>Returns why the runner's checks fail the vector's observed value, or null when they accept it.</summary>
    private static string? Judge(JsonNode vector)
    {
        var actual = vector.At("actual");
        var strings = actual.At("strings").Strings().ToList();
        var secrets = vector.At("secrets").Strings().ToList();
        foreach (var (key, wanted) in vector.At("expect").Entries())
        {
            var problem = key switch
            {
                "secretsAbsent" => wanted.Bool() == true
                && OutcomeChecker.LeakedSecret(secrets, strings) is not null
                    ? "a secret appears in a form"
                    : null,
                "stringFormsOmit" => OutcomeChecker.FirstShown(wanted.Strings(), strings),
                "messageNotContains" => OutcomeChecker.FirstShown(
                    wanted.Strings(),
                    [actual.At("message").Str() ?? string.Empty]
                ),
                "exactlyOnce" => wanted
                    .Strings()
                    .FirstOrDefault(name =>
                        actual
                            .At("headers")
                            .Items()
                            .Count(header =>
                                string.Equals(
                                    header.Items().First().Str(),
                                    name,
                                    StringComparison.OrdinalIgnoreCase
                                )
                            ) != 1
                    ),
                "uuid4" => actual
                    .At("headers")
                    .Items()
                    .Where(header =>
                        string.Equals(
                            header.Items().First().Str(),
                            wanted.Str(),
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    .Select(header => header.Items().Last().Str())
                    .ToList()
                    is { Count: 1 } values
                && Matcher.IsUuid4(values[0])
                    ? null
                    : "not one version 4 UUID",
                "replayed" => Matcher.Match(actual.At("meta").At("replayed"), wanted)
                    ? null
                    : "meta.replayed differs",
                "requestIds" => Matcher.Match(actual.At("requestIds"), wanted)
                    ? null
                    : "requestIds differ",
                "hasCause" => wanted.Bool() == true && actual.At("cause") is null
                    ? "the error dropped its cause"
                    : null,
                "serialisedKeeps" => wanted
                    .Strings()
                    .FirstOrDefault(name => !actual.At("serialised").Has(name)),
                "serialisedDrops" => wanted
                    .Strings()
                    .FirstOrDefault(name => actual.At("serialised").Has(name)),
                "searchInputsOmit" => OutcomeChecker.FirstShown(
                    wanted.Strings(),
                    [actual.At("searchInputs").Compact()]
                ),
                "absentFields" => Matcher.Match(
                    actual.At("object"),
                    new JsonObject(
                        wanted
                            .Strings()
                            .Select(name => new KeyValuePair<string, JsonNode?>(
                                name,
                                JsonValue.Create("$absent")
                            ))
                    )
                )
                    ? null
                    : "a field that must be absent holds a value",
                _ => OutcomeChecker
                    .Check(
                        "s1",
                        null,
                        vector.At("expect")!,
                        new JsonObject(),
                        new Dictionary<string, string>(),
                        false
                    )
                    .FirstOrDefault(),
            };
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void TheRunnersChecksJudgeEachVectorAsItsFileSays(string id)
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var vector = Load().At("vectors").Items().Single(item => item.At("id").Str() == id)!;
        var problem = Judge(vector);
        Assert.Equal(vector.At("mustFail").Bool() == true, problem is not null);
    }

    [Fact]
    public void AnExpectedAbsentMatchesAMissingOrNullKeyAtEveryLevel()
    {
        var expected = JsonNode.Parse("""{"a": "$absent", "b": {"c": "$absent", "d": 1}}""");
        Assert.True(Matcher.Match(JsonNode.Parse("""{"b": {"d": 1}}"""), expected));
        Assert.True(
            Matcher.Match(JsonNode.Parse("""{"a": null, "b": {"c": null, "d": 1}}"""), expected)
        );
        Assert.False(Matcher.Match(JsonNode.Parse("""{"a": 1, "b": {"d": 1}}"""), expected));
        Assert.False(Matcher.Match(JsonNode.Parse("""{"b": {"c": 2, "d": 1}}"""), expected));
        Assert.Empty(Matcher.Missing(JsonNode.Parse("""{"b": {"d": 1}}"""), expected, "x"));
        Assert.NotEmpty(
            Matcher.Missing(JsonNode.Parse("""{"b": {"c": 2, "d": 1}}"""), expected, "x")
        );
    }
}
