using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Loads the conformance corpus: the manifest, the expanded scenarios, webhook vectors and byte-exact bodies.</summary>
internal static class Corpus
{
    internal const string Language = "dotnet";
    internal const double DefaultClockStart = 1_796_126_400;

    private static readonly Lazy<JsonNode?> ErrorsData = new(() =>
        JsonUtil.ReadFile(ContractPath("errors.json"))
    );
    private static readonly Lazy<Dictionary<string, string>> Symbols = new(LoadSymbols);
    private static readonly Lazy<IReadOnlyList<ManifestEntry>> LazyManifest = new(LoadManifest);
    private static readonly Lazy<IReadOnlyDictionary<string, Condition>> LazyConditions = new(
        LoadConditions
    );

    internal static string Root { get; } = FindRoot();

    internal static string ConformanceDir { get; } = Path.Combine(Root, "conformance");

    internal static string ManifestPath { get; } =
        Path.Combine(ConformanceDir, "scenarios", "manifest.json");

    /// <summary>Gets the committed skips file; the contract allows none from 1.0.0, so it is an empty list.</summary>
    internal static string SkipsPath { get; } = Path.Combine(Root, "conformance-skips.json");

    /// <summary>Gets a value indicating whether this build runs on .NET Framework, whose HTTP stack differs.</summary>
    internal static bool IsNet481 =>
#if ALSOASKED_NET481
        true;
#else
        false;
#endif

    /// <summary>Gets a value indicating whether the conformance submodule is checked out.</summary>
    internal static bool Present => File.Exists(ManifestPath);

    internal static IReadOnlyList<ManifestEntry> Manifest => LazyManifest.Value;

    /// <summary>Gets the name of every webhook vector this SDK owes a result for, whether or not a scenario names it.</summary>
    internal static IReadOnlyList<string> VectorNames =>
        [
            .. JsonUtil
                .ReadFile(ManifestPath)
                .At("vectors")
                .Items()
                .Where(item =>
                    AppliesToLanguage(
                        item.At("onlyFor").Strings().ToList() is { Count: > 0 } only ? only : null
                    )
                )
                .Select(item => item.At("name").Str()!),
        ];

    internal static bool InCi =>
        string.Equals(
            Environment.GetEnvironmentVariable("CI"),
            "true",
            StringComparison.OrdinalIgnoreCase
        );

    private static string ContractPath(string file) =>
        Path.Combine(Root, "conformance", "contract", file);

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AlsoAsked.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "The repository root (AlsoAsked.slnx) isn't above the test binaries."
        );
    }

    private static IReadOnlyList<ManifestEntry> LoadManifest()
    {
        var root = JsonUtil.ReadFile(ManifestPath);
        var entries = new List<ManifestEntry>();
        foreach (var item in root.At("scenarios").Items())
        {
            var cases = item.At("cases")
                .Items()
                .Select(c => new ManifestCase(
                    c.At("name").Str()!,
                    c.Has("onlyFor") ? c.At("onlyFor").Strings().ToList() : null,
                    c.At("requires").Str()
                ))
                .ToList();
            entries.Add(
                new ManifestEntry(
                    item.At("id").Str()!,
                    item.At("file").Str()!,
                    item.At("tags").Strings().ToList(),
                    item.Has("onlyFor") ? item.At("onlyFor").Strings().ToList() : null,
                    item.At("requires").Str(),
                    cases
                )
            );
        }

        return entries;
    }

    /// <summary>
    /// Loads the manifest's <c>conditions</c> (contract/requires.json): each <c>requires</c> with the passes it may
    /// leave out and, where it names them, the languages that may claim it.
    /// </summary>
    private static IReadOnlyDictionary<string, Condition> LoadConditions() =>
        JsonUtil
            .ReadFile(ManifestPath)
            .At("conditions")
            .Items()
            .ToDictionary(
                item => item.At("requires").Str()!,
                item => new Condition(
                    item.At("passes").Strings().ToList(),
                    item.Has("languages") ? item.At("languages").Strings().ToList() : null
                ),
                StringComparer.Ordinal
            );

    private static Dictionary<string, string> LoadSymbols()
    {
        var names = JsonUtil.ReadFile(Path.Combine(ConformanceDir, "contract", "names.json"));
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in names.At("rows").Items())
        {
            var cell = row.At("cells").At(Language);
            if (cell.At("symbol").Str() is { } symbol)
            {
                map[row.At("id").Str()!] = symbol.Split('.').Last();
            }
        }

        return map;
    }

    /// <summary>Counts the expanded scenario files on disk.</summary>
    internal static int ExpandedScenarioFiles()
    {
        var directory = Path.Combine(ConformanceDir, "scenarios", "expanded");
        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories).Count()
            : 0;
    }

    internal static bool AppliesToLanguage(IReadOnlyList<string>? onlyFor) =>
        onlyFor is null || onlyFor.Contains(Language);

    /// <summary>Reports whether this runtime meets a <c>requires</c> condition of CONTRACT "Runners".</summary>
    internal static bool RuntimeMeets(string requirement) => RuntimeMeets(requirement, IsNet481);

    /// <summary>Reports whether a runtime meets a <c>requires</c> condition, on .NET Framework or not.</summary>
    internal static bool RuntimeMeets(string requirement, bool netFramework)
    {
        if (
            requirement.Contains("zstd", StringComparison.OrdinalIgnoreCase)
            || requirement.Contains("brotli", StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        // HttpWebRequest under .NET Framework's HttpClientHandler resends a request after a reset, and its headers,
        // with no NonValidated view, hand over a re-formatted Retry-After and Date.
        if (
            requirement.Contains("doesn't resend a request", StringComparison.Ordinal)
            || requirement.Contains("gives the raw Retry-After", StringComparison.Ordinal)
            || requirement.Contains("gives the raw Date", StringComparison.Ordinal)
        )
        {
            return !netFramework;
        }

        // The default HttpClient follows redirects on every .NET runtime.
        return !requirement.Contains(
            "default HTTP client doesn't follow a redirect",
            StringComparison.Ordinal
        );
    }

    /// <summary>Returns the first <c>requires</c> of a scenario or case that doesn't hold here, or null.</summary>
    internal static string? UnmetRequirement(
        ManifestEntry entry,
        ManifestCase? caseEntry,
        bool? netFramework = null
    ) =>
        new[] { entry.Requires, caseEntry?.Requires }.FirstOrDefault(requirement =>
            requirement is not null && !RuntimeMeets(requirement, netFramework ?? IsNet481)
        );

    /// <summary>
    /// Returns the passes a scenario or case leaves out here, each with its reason: those the manifest's
    /// <c>conditions</c> let an unmet <c>requires</c> leave out for this language (today only the socket pass). The
    /// in-process pass and every negative control always run (CONTRACT.md, "Runners").
    /// </summary>
    internal static IReadOnlyDictionary<string, string> LeftOutPasses(
        ManifestEntry entry,
        ManifestCase? caseEntry,
        bool? netFramework = null
    )
    {
        var leftOut = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entry.Tags.Contains("negative-control"))
        {
            return leftOut;
        }

        foreach (var requirement in new[] { entry.Requires, caseEntry?.Requires })
        {
            if (
                requirement is null
                || RuntimeMeets(requirement, netFramework ?? IsNet481)
                || !LazyConditions.Value.TryGetValue(requirement, out var condition)
                || !(condition.Languages?.Contains(Language) ?? true)
            )
            {
                continue;
            }

            foreach (var pass in condition.Passes)
            {
                leftOut.TryAdd(pass, $"{requirement}: doesn't hold on this runtime");
            }
        }

        return leftOut;
    }

    private static readonly Regex Placeholder = new(
        @"\{(?<name>[A-Za-z]+(?:\.[A-Za-z0-9_]+)*)\}",
        RegexOptions.CultureInvariant
    );

    /// <summary>Fills a message part's <c>{concept}</c> and <c>{call.name}</c> placeholders from this SDK's names.</summary>
    internal static string Fill(string text, IReadOnlyDictionary<string, string> values) =>
        Placeholder.Replace(text, match =>
        {
            var name = match.Groups["name"].Value;
            if (values.TryGetValue(name, out var given))
            {
                return given;
            }

            if (name.StartsWith("call.", StringComparison.Ordinal))
            {
                var form = ErrorsData
                    .Value.At("callForms")
                    .At(name.Substring(5))
                    .At(Language)
                    .Str();
                if (form is not null)
                {
                    return Fill(form, values);
                }
            }

            return Symbols.Value.TryGetValue(name, out var symbol) ? symbol : match.Value;
        });

    /// <summary>Merges one case over a scenario, as the mock server's <c>merge_case</c> does.</summary>
    private static JsonObject MergeCase(JsonObject scenario, JsonNode? caseData)
    {
        var merged = (JsonObject)scenario.DeepClone();
        merged.Remove("cases");
        if (caseData.Has("client"))
        {
            var client = new JsonObject();
            foreach (var (key, value) in scenario.At("client").Entries())
            {
                client[key] = value.Clone();
            }

            foreach (var (key, value) in caseData.At("client").Entries())
            {
                client[key] = value.Clone();
            }

            merged["client"] = client;
        }

        foreach (var key in new[] { "exchanges", "expect", "onlyFor" })
        {
            if (caseData.Has(key))
            {
                merged[key] = caseData.At(key).Clone();
            }
        }

        return merged;
    }

    internal static JsonObject LoadScenario(string id, string? caseName)
    {
        var entry = Manifest.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException($"no scenario {id}");
        var scenario = (JsonObject)JsonUtil.ReadFile(Path.Combine(ConformanceDir, entry.File))!;
        return caseName is null ? scenario : MergeCase(scenario, scenario.At("cases").At(caseName));
    }

    internal static JsonNode LoadVector(string name) =>
        JsonUtil.ReadFile(Path.Combine(ConformanceDir, "webhooks", "vectors", name + ".json"))!;

    internal static double ParseTime(string value) =>
        DateTimeOffset
            .Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
            .ToUnixTimeMilliseconds() / 1000d;

    internal static string ApiKeyOf(JsonNode? scenario)
    {
        var client = scenario.At("client");
        var value = client.At("apiKey").Str() ?? client.At("env").At("ALSOASKED_API_KEY").Str();
        return value switch
        {
            "$sandboxKey" => "aa-sandbox-conformance0000000000000000000000000000",
            "$liveKey" => "aa-live-conformance0000000000000000000000000000",
            null => string.Empty,
            _ => value,
        };
    }

    /// <summary>The secrets a scenario's outcomes must not show: its API key, and the signing key of each webhook vector a step names.</summary>
    internal static List<string> SecretsOf(JsonNode scenario)
    {
        var secrets = new List<string>();
        if (ApiKeyOf(scenario) is { Length: > 0 } apiKey)
        {
            secrets.Add(apiKey);
        }

        foreach (var step in scenario.At("steps").Items())
        {
            if (step.At("args").At("vector").Str() is { } name)
            {
                var key = VectorRunner.Key(LoadVector(name));
                if (key.Trim().Length > 0)
                {
                    secrets.Add(key);
                }
            }
        }

        return secrets;
    }

    /// <summary>The synthetic webhook signing keys of the vectors: SHA-384 of a fixed sentence.</summary>
    internal static string SyntheticKey(int index)
    {
        var bytes = Encoding.UTF8.GetBytes(
            $"also-asked-sdk-conformance synthetic webhook signing key {index}"
        );
        using var sha = SHA384.Create();
        return BitConverter
            .ToString(sha.ComputeHash(bytes))
            .Replace("-", string.Empty)
            .ToLowerInvariant();
    }

    /// <summary>The bytes of a scripted reply's body.</summary>
    internal static byte[] ReplyBody(JsonNode? reply)
    {
        var body = reply.At("body");
        if (body is null)
        {
            return [];
        }

        if (body.Has("json"))
        {
            return Encoding.UTF8.GetBytes(body.At("json").Compact());
        }

        if (body.Has("text"))
        {
            return Encoding.UTF8.GetBytes(body.At("text").Str() ?? string.Empty);
        }

        if (body.Has("file"))
        {
            return ReadBodyFile(body.At("file").Str()!);
        }

        var generated = body.At("generated");
        var kind = generated.At("kind").Str();
        if (kind == "search")
        {
            return GeneratedSearch(
                (int)(generated.At("terms").Num() ?? 1),
                (int)(generated.At("depth").Num() ?? 2)
            );
        }

        var size = (int)(generated.At("bytes").Num() ?? 0);
        if (kind == "filler-html")
        {
            var text =
                "<html><body>"
                + string.Concat(Enumerable.Repeat("<p>Bad gateway.</p>", (size / 19) + 1));
            return Encoding.UTF8.GetBytes(text.Substring(0, size));
        }

        return Enumerable.Repeat((byte)'x', size).ToArray();
    }

    /// <summary>Reads a file under <c>scenarios/</c>; a <c>.b64</c> file holds base64 of the bytes.</summary>
    internal static byte[] ReadBodyFile(string relative)
    {
        var path = Path.Combine(ConformanceDir, "scenarios", relative);
        return relative.EndsWith(".b64", StringComparison.Ordinal)
            ? Convert.FromBase64String(File.ReadAllText(path).Trim())
            : File.ReadAllBytes(path);
    }

    private static JsonObject GeneratedResult(int[] position, int level, int depth)
    {
        var children = new JsonArray();
        if (level < depth)
        {
            for (var index = 1; index <= 3; index++)
            {
                children.Add(GeneratedResult([.. position, index], level + 1, depth));
            }
        }

        var positions = new JsonArray();
        foreach (var part in position)
        {
            positions.Add(part);
        }

        return new JsonObject
        {
            ["question"] = $"Generated question at {string.Join(".", position)}?",
            ["position"] = positions,
            ["answer_excerpt"] = new string('x', 100),
            ["answer_href"] = $"https://example.com/{string.Join("/", position)}",
            ["answer_page_title"] = "Example",
            ["ai_overview"] = false,
            ["ai_overview_hrefs"] = new JsonArray(),
            ["ai_overview_page_titles"] = new JsonArray(),
            ["results"] = children,
        };
    }

    private static byte[] GeneratedSearch(int terms, int depth)
    {
        var queries = new JsonArray();
        for (var index = 0; index < terms; index++)
        {
            queries.Add(
                new JsonObject
                {
                    ["term"] = $"generated term {index}",
                    ["status"] = "success",
                    ["language_fallback"] = false,
                    ["region_fallback"] = false,
                    ["results"] = new JsonArray(GeneratedResult([1], 1, depth)),
                }
            );
        }

        var search = new JsonObject
        {
            ["id"] = "9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba",
            ["language"] = "en",
            ["region"] = "gb",
            ["latitude"] = 51.5072,
            ["longitude"] = -0.1276,
            ["status"] = "success",
            ["deleted"] = false,
            ["depth"] = depth,
            ["cached"] = false,
            ["created_at"] = "2023-01-01T00:00:00+00:00",
            ["updated_at"] = "2023-01-01T00:00:00+00:00",
            ["cached_at"] = null,
            ["queries"] = queries,
        };
        return Encoding.UTF8.GetBytes(search.ToJsonString());
    }
}
