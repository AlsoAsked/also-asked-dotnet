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
        var headers = HeaderPairs(actual);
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
                    .SelectMany(name => InProcessTransport.ExactlyOnceProblems(headers, name))
                    .FirstOrDefault(),
                "uuid4" => InProcessTransport
                    .Uuid4Problems(headers, wanted.Str()!)
                    .FirstOrDefault(),
                "replayed" => OutcomeChecker
                    .CheckMeta(
                        "s1",
                        new ResponseMeta
                        {
                            Replayed = actual.At("meta").At("replayed").Bool() ?? false,
                        },
                        new JsonObject { ["replayed"] = wanted.Clone() }
                    )
                    .FirstOrDefault(),
                "requestIds" => Matcher.Match(actual.At("requestIds"), wanted)
                    ? null
                    : "requestIds differ",
                "hasCause" or "searchInputsOmit" => JudgeCause(vector, actual),
                // .NET errors have no serialisation round trip, so the runner checks neither serialised key; these
                // keep the checker vectors' documented behaviour.
                "serialisedKeeps" => wanted
                    .Strings()
                    .FirstOrDefault(name => !actual.At("serialised").Has(name)),
                "serialisedDrops" => wanted
                    .Strings()
                    .FirstOrDefault(name => actual.At("serialised").Has(name)),
                "match" => Matcher.Match(actual.At("value"), wanted)
                    ? null
                    : "the value doesn't match the expectation",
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

    private static List<KeyValuePair<string, string>> HeaderPairs(JsonNode? actual) =>
        actual
            .At("headers")
            .Items()
            .Select(header => new KeyValuePair<string, string>(
                header.Items().First().Str()!,
                header.Items().Last().Str()!
            ))
            .ToList();

    // The real checker reads hasCause from an exception and searchInputsOmit from the error dump.
    private static string? JudgeCause(JsonNode vector, JsonNode? actual)
    {
        var error = actual.At("cause") is null
            ? new InvalidOperationException("outer")
            : new InvalidOperationException(
                "outer",
                new InvalidOperationException(actual.At("cause").Str() ?? "the cause")
            );
        var dump = new JsonObject { ["searchInputs"] = actual.At("searchInputs").Clone() };
        return OutcomeChecker.CheckCause("s1", error, dump, vector.At("expect")!).FirstOrDefault();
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

    [Fact]
    public void AHasCauseFalseExpectationAcceptsNoCauseAndRejectsACause()
    {
        var want = JsonNode.Parse("""{"hasCause":false}""")!;

        Assert.Empty(
            OutcomeChecker.CheckCause(
                "s1",
                new InvalidOperationException("outer"),
                new JsonObject(),
                want
            )
        );
        Assert.NotEmpty(
            OutcomeChecker.CheckCause(
                "s1",
                new InvalidOperationException("outer", new InvalidOperationException("inner")),
                new JsonObject(),
                want
            )
        );
    }

    [Fact]
    public void HeaderMetaAndRequestChecksRejectTheirFailures()
    {
        var once = new List<KeyValuePair<string, string>>
        {
            new("User-Agent", "also-asked-dotnet/1.0.0"),
        };
        var twice = new List<KeyValuePair<string, string>>
        {
            new("User-Agent", "also-asked-dotnet/1.0.0"),
            new("user-agent", "injected/1.0"),
        };
        Assert.Empty(InProcessTransport.ExactlyOnceProblems(once, "User-Agent"));
        Assert.NotEmpty(InProcessTransport.ExactlyOnceProblems(twice, "User-Agent"));
        Assert.NotEmpty(
            InProcessTransport.Uuid4Problems(
                [new KeyValuePair<string, string>("Idempotency-Key", "not-a-uuid")],
                "Idempotency-Key"
            )
        );
        Assert.NotEmpty(
            OutcomeChecker.CheckMeta(
                "s1",
                new ResponseMeta { Replayed = true },
                JsonNode.Parse("""{"replayed":false}""")!
            )
        );
        Assert.Empty(
            OutcomeChecker.CheckMeta(
                "s1",
                new ResponseMeta { Replayed = false },
                JsonNode.Parse("""{"replayed":false}""")!
            )
        );
        Assert.NotEmpty(
            OutcomeChecker.CheckCause(
                "s1",
                new InvalidOperationException("outer"),
                new JsonObject
                {
                    ["searchInputs"] = JsonNode.Parse(
                        """{"terms":["a"],"options":{"idempotencyKey":"k"}}"""
                    ),
                },
                JsonNode.Parse("""{"searchInputsOmit":["k"]}""")!
            )
        );
    }
}
