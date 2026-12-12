using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The public doc comments carry the contract's blocking times and the examples' code.</summary>
public sealed class DocCommentTests
{
    private const string Client = "M:AlsoAsked.AlsoAskedClient.";

    private static readonly (string Member, string Example)[] Examples =
    [
        (Client + "GetAccountAsync(", "GetAccount"),
        (Client + "ListSearchesAsync(", "ListSearches"),
        (Client + "GetSearchAsync(", "GetSearch"),
        (Client + "DeleteSearchAsync(", "DeleteSearch"),
        (Client + "PerformSearchAsync(", "PerformSearch"),
        (Client + "StartSearchAsync(", "StartAndWait"),
        (Client + "WaitForSearchAsync(", "WaitTimeout"),
        (Client + "IterateSearchesAsync(", "IterateSearches"),
        (Client + "NewIdempotencyKey", "IdempotencyKey"),
        ("T:AlsoAsked.Webhooks", "VerifyWebhook"),
        ("T:AlsoAsked.Testing.WebhookSigner", "SignWebhook"),
    ];

    [Fact]
    public void EveryMethodStatesItsWorstCaseBlockingTimeUnderTheDefaults()
    {
        var times = BlockingTimes();
        var read = Phrase(times.Read);
        (string Member, string Figure)[] expected =
        [
            (Client + "GetAccountAsync(", read),
            (Client + "ListSearchesAsync(", read),
            (Client + "GetSearchAsync(", read),
            (Client + "DeleteSearchAsync(", read),
            (Client + "IterateSearchesAsync(", read),
            (Client + "StartSearchAsync(", Phrase(times.Start)),
            (Client + "PerformSearchAsync(", Phrase(times.Perform)),
            (Client + "PerformSearchAsync(", Phrase(times.Whole)),
            (Client + "WaitForSearchAsync(", Phrase(times.Whole)),
            ("P:AlsoAsked.AlsoAskedClientOptions.MaxRetryWait", read),
        ];

        foreach (var (member, figure) in expected)
        {
            Assert.Contains(figure, Collapse(Doc(member)), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryMethodWithABlockingTimeSaysALargeBodyAddsTime()
    {
        foreach (
            var member in new[]
            {
                "GetAccountAsync(",
                "ListSearchesAsync(",
                "GetSearchAsync(",
                "DeleteSearchAsync(",
                "StartSearchAsync(",
                "PerformSearchAsync(",
                "WaitForSearchAsync(",
                "IterateSearchesAsync(",
            }
        )
        {
            Assert.Contains(
                "Reading a large body adds time that only the body inactivity limit bounds",
                Collapse(Doc(Client + member)),
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public void TheExamplesInTheDocCommentsAreTheExamplesRegions()
    {
        foreach (var (member, example) in Examples)
        {
            var code = Doc(member).Descendants("code").Single().Value;

            Assert.Equal(Region(example), Lines(code));
        }
    }

    private static string Phrase(double seconds) =>
        $"{seconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds (about {(seconds / 60).ToString("0.0", CultureInfo.InvariantCulture)} minutes)";

    private static string Collapse(XElement element) => Regex.Replace(element.Value, @"\s+", " ");

    private static XElement Doc(string memberPrefix)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "AlsoAsked.xml");
        Assert.SkipUnless(
            File.Exists(path),
            "The library's XML documentation isn't next to the tests."
        );
        var members = XDocument
            .Load(path)
            .Descendants("member")
            .Where(member =>
                ((string?)member.Attribute("name") ?? "").StartsWith(
                    memberPrefix,
                    StringComparison.Ordinal
                )
            )
            .ToList();
        return members.Count == 1
            ? members[0]
            : throw new InvalidOperationException(
                $"{memberPrefix} matches {members.Count} documented members."
            );
    }

    // The doc comment's lines without their common indent and without blank lines at either end.
    private static List<string> Lines(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r', ' ', '\t')).ToList();
        while (lines.Count > 0 && lines[0].Length == 0)
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var indent = lines
            .Where(line => line.Length > 0)
            .Select(line => line.Length - line.TrimStart().Length)
            .DefaultIfEmpty(0)
            .Min();
        return lines.Select(line => line.Length == 0 ? line : line.Substring(indent)).ToList();
    }

    private static List<string> Region(string example)
    {
        var path = Path.Combine(Corpus.Root, "examples", "core", example, "Program.cs");
        Assert.SkipUnless(File.Exists(path), "The examples aren't checked out.");
        var all = File.ReadAllText(path).Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var start = all.FindIndex(line =>
            line.StartsWith("// snippet:start", StringComparison.Ordinal)
        );
        var end = all.FindIndex(line =>
            line.StartsWith("// snippet:end", StringComparison.Ordinal)
        );
        return Lines(string.Join("\n", all.Skip(start + 1).Take(end - start - 1)));
    }

    // The same computation as conformance/tools/contract.py's blocking_times.
    private static (double Read, double Start, double Perform, double Whole) BlockingTimes()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var defaults = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "contract", "defaults.json"))
        )!;
        JsonNode Option(string name) =>
            defaults["options"]!.AsArray().Single(entry => (string?)entry!["name"] == name)!;
        double Limit(string name) =>
            (double)
                defaults["limits"]!.AsArray().Single(entry => (string?)entry!["name"] == name)![
                    "value"
                ]!;

        var timeout = Option("requestTimeout")["default"]!;
        var other = (double)timeout["other"]!;
        var sync = (double)timeout["synchronousPerformSearchPost"]!;
        var attempts = (int)Option("maxRetries")["default"]! + 1;
        var cap = Limit("backoffCap");
        var rateLimitWait =
            (double)Option("maxRetryWait")["default"]!
            + (double)
                defaults["limits"]!
                    .AsArray()
                    .Single(entry => (string?)entry!["name"] == "retryAfterJitter")!["value"]![1]!;

        var read = Worst(other, other, attempts, cap, rateLimitWait);
        return (
            read,
            read + Limit("startSearchConflictBudget"),
            Worst(sync, other, attempts, cap, rateLimitWait),
            (double)Option("waitTimeout")["default"]!
        );
    }

    // The worst time to the last attempt's headers over every order of earlier outcomes: each earlier attempt
    // either times out (its timeout plus the backoff cap) or gets a quick 429 (the longest Retry-After sleep).
    private static double Worst(
        double first,
        double afterAmbiguous,
        int attempts,
        double cap,
        double rateLimitWait
    )
    {
        var worst = 0d;
        for (var mask = 0; mask < 1 << (attempts - 1); mask++)
        {
            double total = 0;
            var timeout = first;
            for (var index = 0; index < attempts - 1; index++)
            {
                if ((mask >> index & 1) == 1)
                {
                    total += timeout + cap;
                    timeout = afterAmbiguous;
                }
                else
                {
                    total += rateLimitWait;
                }
            }

            worst = Math.Max(worst, total + timeout);
        }

        return worst;
    }
}
