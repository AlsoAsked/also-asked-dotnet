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

    private static readonly HashSet<string> RowsWithoutDotnetSymbol = new(StringComparer.Ordinal)
    {
        "helper.isAlsoAskedError",
    };

    private static void RequireCorpus()
    {
        if (Corpus.Present)
        {
            return;
        }

        const string Message =
            "The conformance directory is empty; run `git submodule update --init`.";
        if (Corpus.InCi)
        {
            Assert.Fail(Message);
        }

        Assert.Skip(Message);
    }

    private static void RequireExamples()
    {
        if (Directory.Exists(Path.Combine(Corpus.Root, "examples")))
        {
            return;
        }

        const string Message = "The examples aren't checked out.";
        if (Corpus.InCi)
        {
            Assert.Fail(Message);
        }

        Assert.Skip(Message);
    }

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
    public void TheResendSentenceOfTheSearchMethodsNamesTheContractsCallForm()
    {
        RequireCorpus();
        var form = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "contract", "errors.json"))
        )!["callForms"]!["performSearchWithKey"]!["dotnet"]!
            .GetValue<string>()
            .Replace("{idempotencyKey}", "...", StringComparison.Ordinal);
        foreach (var member in new[] { "PerformSearchAsync(", "StartSearchAsync(" })
        {
            var text = Collapse(Doc(Client + member));

            Assert.Contains(form, text, StringComparison.Ordinal);
            Assert.Contains("same terms in the same order", text, StringComparison.Ordinal);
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
    public void EveryOperationAndHelperOfTheNamesTableHasItsOwnExampleFromARegion()
    {
        RequireCorpus();
        var rows = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "contract", "names.json"))
        )!["rows"]!
            .AsArray()
            .Select(row => row!)
            .ToList();
        var regions = Regions();
        var checkedRows = 0;
        var rowsWithoutSymbol = new List<string>();
        var opHelperRows = 0;

        foreach (var row in rows)
        {
            var id = (string)row["id"]!;
            if (
                !(
                    id.StartsWith("op.", StringComparison.Ordinal)
                    || id.StartsWith("helper.", StringComparison.Ordinal)
                )
            )
            {
                continue;
            }

            opHelperRows++;
            var symbol = (string?)row["cells"]?["dotnet"]?["symbol"];
            if (symbol is null)
            {
                rowsWithoutSymbol.Add(id);
                continue;
            }

            var owner = OwnerOf(rows, row, id);
            var members = DocMembers(owner, symbol);

            Assert.True(members.Count > 0, $"{id}: no documented member {owner}.{symbol}.");
            Assert.True(regions.ContainsKey(id), $"{id}: no example region lists the concept.");
            foreach (var member in members)
            {
                var code = member.Descendants("example").Descendants("code").SingleOrDefault();
                Assert.True(
                    code is not null,
                    $"{id}: {member.Attribute("name")} has no <example>."
                );
                var lines = Lines(code!.Value);
                Assert.True(
                    regions[id].Any(region => region.SequenceEqual(lines)),
                    $"{id}: the example of {member.Attribute("name")} is none of the regions that list it."
                );
            }

            checkedRows++;
        }

        Assert.Equal(
            RowsWithoutDotnetSymbol.Order(StringComparer.Ordinal),
            rowsWithoutSymbol.Order(StringComparer.Ordinal)
        );
        Assert.Equal(opHelperRows - rowsWithoutSymbol.Count, checkedRows);
        Assert.True(checkedRows >= 19, $"Only {checkedRows} rows of the names table were checked.");
    }

    // The type that declares a row's member: its own `owner`, the type in `helper.<Type>.<name>`, or the client.
    private static string OwnerOf(List<JsonNode> rows, JsonNode row, string id)
    {
        if ((string?)row["cells"]?["dotnet"]?["owner"] is { } owner)
        {
            return (string)
                rows.Single(candidate => (string)candidate["id"]! == owner)["cells"]!["dotnet"]![
                    "symbol"
                ]!;
        }

        var parts = id.Split('.');
        return parts.Length == 3 && id.StartsWith("helper.", StringComparison.Ordinal)
            ? "AlsoAsked." + parts[1]
            : "AlsoAsked.AlsoAskedClient";
    }

    // Every documented method or property of the owner with the symbol's name, overloads included.
    private static List<XElement> DocMembers(string owner, string symbol)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "AlsoAsked.xml");
        Assert.True(File.Exists(path), "The library's XML documentation isn't next to the tests.");
        var name = new Regex(
            "^[MP]:" + Regex.Escape(owner + "." + symbol) + @"(\(|``|$)",
            RegexOptions.CultureInvariant
        );
        return XDocument
            .Load(path)
            .Descendants("member")
            .Where(member => name.IsMatch((string?)member.Attribute("name") ?? ""))
            .ToList();
    }

    // The regions of every example program, by the concepts their snippet:start line lists.
    private static Dictionary<string, List<List<string>>> Regions()
    {
        RequireExamples();
        var regions = new Dictionary<string, List<List<string>>>(StringComparer.Ordinal);
        var directory = Path.Combine(Corpus.Root, "examples");
        foreach (
            var path in Directory.EnumerateFiles(
                directory,
                "Program.cs",
                SearchOption.AllDirectories
            )
        )
        {
            var all = File.ReadAllText(path)
                .Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .ToList();
            if (all.Count == 0 || !all[0].StartsWith("// snippet:start", StringComparison.Ordinal))
            {
                continue;
            }

            var end = all.FindIndex(line =>
                line.StartsWith("// snippet:end", StringComparison.Ordinal)
            );
            var lines = Lines(string.Join("\n", all.Skip(1).Take(end - 1)));
            foreach (var concept in all[0].Split(' ').Skip(2))
            {
                if (!regions.TryGetValue(concept, out var list))
                {
                    regions[concept] = list = [];
                }

                list.Add(lines);
            }
        }

        return regions;
    }

    private static string Phrase(double seconds) =>
        $"{seconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds (about {(seconds / 60).ToString("0.0", CultureInfo.InvariantCulture)} minutes)";

    private static string Collapse(XElement element) => Regex.Replace(element.Value, @"\s+", " ");

    private static XElement Doc(string memberPrefix)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "AlsoAsked.xml");
        Assert.True(File.Exists(path), "The library's XML documentation isn't next to the tests.");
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

    // The same computation as conformance/tools/contract.py's blocking_times.
    private static (double Read, double Start, double Perform, double Whole) BlockingTimes()
    {
        RequireCorpus();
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
