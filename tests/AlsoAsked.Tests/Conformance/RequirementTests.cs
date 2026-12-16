using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The <c>requires</c> conditions of the manifest, decided for .NET and for .NET Framework.</summary>
public sealed class RequirementTests
{
    private const string NoResend =
        "the HTTP stack doesn't resend a request after a connection reset";
    private const string RawRetryAfter = "the HTTP stack gives the raw Retry-After header text";
    private const string RawDate = "the HTTP stack gives the raw Date header text";
    private const string NoRedirect = "the stack's default HTTP client doesn't follow a redirect";

    [Theory]
    [InlineData(NoResend, false, true)]
    [InlineData(NoResend, true, false)]
    [InlineData(RawRetryAfter, false, true)]
    [InlineData(RawRetryAfter, true, false)]
    [InlineData(RawDate, false, true)]
    [InlineData(RawDate, true, false)]
    [InlineData(NoRedirect, false, false)]
    [InlineData(NoRedirect, true, false)]
    [InlineData("the HTTP stack delivers a 407 response", false, true)]
    [InlineData("the HTTP stack delivers a 407 response", true, true)]
    [InlineData("the SDK can bound an injected client's time to headers per request", false, true)]
    [InlineData("the SDK can bound an injected client's time to headers per request", true, true)]
    [InlineData("brotli is importable", false, false)]
    [InlineData("httpx2 asks for zstd: Python 3.14 or later, or backports.zstd", false, false)]
    [InlineData("a condition no runner knows", true, true)]
    public void EachConditionHoldsOrNotOnEachRuntime(
        string requirement,
        bool netFramework,
        bool holds
    )
    {
        Assert.Equal(holds, Corpus.RuntimeMeets(requirement, netFramework));
    }

    [Fact]
    public void TheManifestsConditionsLeaveOutExactlyTheExpectedSocketPasses()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        List<string> LeftOut(bool netFramework) =>
            Corpus
                .Manifest.SelectMany(entry =>
                    (entry.Cases.Count == 0 ? [null] : entry.Cases.Select(c => (ManifestCase?)c))
                        .Where(c =>
                            (entry.OnlyFor?.Contains("dotnet") ?? true)
                            && (c?.OnlyFor?.Contains("dotnet") ?? true)
                        )
                        .SelectMany(c =>
                            Corpus
                                .LeftOutPasses(entry, c, netFramework)
                                .Keys.Select(pass =>
                                    $"{(c is null ? entry.Id : $"{entry.Id}#{c.Name}")} {pass}"
                                )
                        )
                )
                .Order(System.StringComparer.Ordinal)
                .ToList();

        var dotnet = LeftOut(false);
        var framework = LeftOut(true);

        // A condition leaves out only the socket pass: the in-process pass, and every negative control, always run.
        Assert.Equal(ExpectedLeftOut(false), dotnet);
        Assert.Equal(ExpectedLeftOut(true), framework);
        Assert.All(dotnet.Concat(framework), item => Assert.EndsWith(" socket", item));
    }

    [Fact]
    public void ANegativeControlLeavesOutNoPassEvenWithAnUnmetCondition()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        ManifestEntry Entry(string tag) =>
            new("controls/example", "example.json", [tag], null, NoRedirect, []);

        Assert.Equal(["socket"], Corpus.LeftOutPasses(Entry("synthetic"), null).Keys);
        Assert.Empty(Corpus.LeftOutPasses(Entry("negative-control"), null));
    }

    private static bool KnownConditionHolds(string requirement, bool netFramework)
    {
        if (
            requirement.Contains("doesn't resend a request", StringComparison.Ordinal)
            || requirement.Contains("gives the raw Retry-After", StringComparison.Ordinal)
            || requirement.Contains("gives the raw Date", StringComparison.Ordinal)
        )
        {
            return !netFramework;
        }

        if (
            requirement.Contains(
                "default HTTP client doesn't follow a redirect",
                StringComparison.Ordinal
            )
            || requirement.Contains("zstd", StringComparison.OrdinalIgnoreCase)
            || requirement.Contains("brotli", StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        return true;
    }

    private static List<string> ExpectedLeftOut(bool netFramework)
    {
        var conditions = JsonUtil
            .ReadFile(Path.Combine(Corpus.ConformanceDir, "contract", "requires.json"))
            .At("conditions")
            .Items()
            .Select(item =>
                (
                    Requires: item.At("requires").Str()!,
                    Passes: item.At("passes").Strings().ToList(),
                    Languages: item.Has("languages")
                        ? item.At("languages").Strings().ToList()
                        : null
                )
            )
            .ToDictionary(condition => condition.Requires, StringComparer.Ordinal);
        var expected = new SortedSet<string>(StringComparer.Ordinal);
        foreach (
            var entry in Corpus.Manifest.Where(entry =>
                Corpus.AppliesToLanguage(entry.OnlyFor) && !entry.Tags.Contains("negative-control")
            )
        )
        {
            var cases =
                entry.Cases.Count == 0
                    ? new ManifestCase?[] { null }
                    : entry
                        .Cases.Where(caseEntry => Corpus.AppliesToLanguage(caseEntry.OnlyFor))
                        .Cast<ManifestCase?>()
                        .ToArray();
            foreach (var caseEntry in cases)
            {
                foreach (var requirement in new[] { entry.Requires, caseEntry?.Requires })
                {
                    if (
                        requirement is null
                        || !conditions.TryGetValue(requirement, out var condition)
                        || (
                            condition.Languages is not null
                            && !condition.Languages.Contains("dotnet")
                        )
                        || KnownConditionHolds(requirement, netFramework)
                    )
                    {
                        continue;
                    }

                    var key = caseEntry is null ? entry.Id : $"{entry.Id}#{caseEntry.Name}";
                    foreach (var pass in condition.Passes)
                    {
                        expected.Add($"{key} {pass}");
                    }
                }
            }
        }

        return expected.ToList();
    }
}
