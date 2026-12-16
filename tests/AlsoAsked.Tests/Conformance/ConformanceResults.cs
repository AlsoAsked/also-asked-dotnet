using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>
/// Collects the raw observation of every scenario, case and vector of a run, checks them with the conformance
/// repository's central checker, and writes the results file (CONTRACT.md, "Runners").
/// </summary>
internal static class ConformanceResults
{
    private const string ObservationFormat = "also-asked-observations/1";

    [SuppressMessage(
        "Style",
        "MA0158:Use System.Threading.Lock",
        Justification = "The tests also build for .NET Framework 4.8.1, which lacks System.Threading.Lock."
    )]
    private static readonly object Gate = new();
    private static readonly Dictionary<string, RunResult> Results = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Dictionary<string, List<JsonObject>>> Observations =
        new(StringComparer.Ordinal);

#if ALSOASKED_NETSTANDARD_BUILD
    internal const string Framework = "netstandard2.0";
    private const string BuildNote = " (netstandard2.0 build)";
#else
    internal const string Framework = "net10.0";
    private const string BuildNote = "";
#endif

    internal static int Count
    {
        get
        {
            lock (Gate)
            {
                return Results
                    .Keys.Concat(Observations.Keys)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
            }
        }
    }

    internal static void Record(string key, RunResult outcome)
    {
        lock (Gate)
        {
            Results[key] = RunResult.Merge(
                Results.TryGetValue(key, out var earlier) ? earlier : null,
                outcome
            );
        }
    }

    internal static void RecordObservation(string key, string pass, JsonObject observation)
    {
        lock (Gate)
        {
            if (!Observations.TryGetValue(key, out var passes))
            {
                passes = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
                Observations[key] = passes;
            }

            if (!passes.TryGetValue(pass, out var list))
            {
                list = [];
                passes[pass] = list;
            }

            list.Add((JsonObject)observation.DeepClone());
        }
    }

    internal static bool AnySocket
    {
        get
        {
            lock (Gate)
            {
                if (
                    Results.Values.Any(result =>
                        result.Pass.Contains("socket") || result.NotApplicable.ContainsKey("socket")
                    )
                )
                {
                    return true;
                }

                return Observations.Values.Any(passes => passes.ContainsKey("socket"));
            }
        }
    }

    /// <summary>Reports whether a scenario or case has its result for a pass: ran that pass, left it out, or was skipped.</summary>
    internal static bool Has(string key, string pass)
    {
        lock (Gate)
        {
            if (
                Observations.TryGetValue(key, out var passes)
                && passes.TryGetValue(pass, out var list)
                && list.Count > 0
            )
            {
                return true;
            }

            return Results.TryGetValue(key, out var result)
                && (
                    result.Pass.Contains(pass)
                    || result.NotApplicable.ContainsKey(pass)
                    || result.Status == "skipped"
                );
        }
    }

    internal static string SdkVersion()
    {
        var informational = typeof(AlsoAskedClient)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? "0.0.0";
        var plus = informational.IndexOf('+');
        return plus < 0 ? informational : informational.Substring(0, plus);
    }

    internal static string OutputPath() =>
        Environment.GetEnvironmentVariable("ALSOASKED_CONFORMANCE_RESULTS") is { Length: > 0 } given
            ? Path.GetFullPath(given)
            : Path.Combine(Corpus.Root, "artifacts", $"conformance-{Framework}.json");

    private static string? Git(params string[] arguments)
    {
        var info = ProcessLaunch.Info(
            "git",
            ["-C", Corpus.ConformanceDir, .. arguments],
            redirect: true
        );
        try
        {
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    // The tag the submodule is checked out at; a checkout without an exact tag has no contract to report.
    internal static string ContractTag() =>
        Git("describe", "--tags", "--exact-match")
        ?? throw new InvalidOperationException(
            "The conformance submodule isn't on a tag: `git -C conformance describe --tags --exact-match` found none."
        );

    private static JsonObject Identity()
    {
        var root = new JsonObject
        {
            ["sdk"] = Corpus.Language,
            ["sdkVersion"] = SdkVersion(),
            ["contract"] = ContractTag(),
        };
        if (Git("rev-parse", "HEAD") is { Length: 40 } commit)
        {
            root["contractCommit"] = commit;
        }

        root["runtime"] = RuntimeInformation.FrameworkDescription + BuildNote;
        return root;
    }

    private static string ObservationPath(string resultsPath, string pass, int slot)
    {
        var suffix = slot == 0 ? pass : $"{pass}-{slot + 1}";
        return Path.Combine(
            Path.GetDirectoryName(resultsPath)!,
            $"{Path.GetFileNameWithoutExtension(resultsPath)}-observations-{suffix}.json"
        );
    }

    private static string CheckedPath(string resultsPath, string pass, int slot)
    {
        var suffix = slot == 0 ? pass : $"{pass}-{slot + 1}";
        return Path.Combine(
            Path.GetDirectoryName(resultsPath)!,
            $"{Path.GetFileNameWithoutExtension(resultsPath)}-checked-{suffix}.json"
        );
    }

    private sealed record ObservationDocument(string Pass, int Slot, JsonObject Document);

    /// <summary>
    /// Dumps the raw observations, has the central checker turn them into result entries, merges the passes and
    /// writes the results file. Returns a path to the results, or the raw observation paths when python3 is absent.
    /// </summary>
    internal static async Task<WriteOutcome> WriteAsync()
    {
        var resultsPath = OutputPath();
        Directory.CreateDirectory(Path.GetDirectoryName(resultsPath)!);
        var identity = Identity();
        var sideResults = new Dictionary<string, RunResult>(StringComparer.Ordinal);
        var observations = new Dictionary<string, List<KeyValuePair<string, List<JsonObject>>>>(
            StringComparer.Ordinal
        );
        lock (Gate)
        {
            foreach (var (key, result) in Results)
            {
                sideResults[key] = result;
            }

            foreach (var (key, passes) in Observations)
            {
                foreach (var (pass, list) in passes)
                {
                    if (!observations.TryGetValue(pass, out var entries))
                    {
                        entries = [];
                        observations[pass] = entries;
                    }

                    entries.Add(new KeyValuePair<string, List<JsonObject>>(key, list));
                }
            }
        }

        var documents = new List<ObservationDocument>();
        foreach (var pass in observations.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            var entries = observations[pass]
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToList();
            var slots = entries.Max(pair => pair.Value.Count);
            for (var slot = 0; slot < slots; slot++)
            {
                var map = new JsonObject();
                foreach (var (key, list) in entries)
                {
                    if (slot < list.Count)
                    {
                        map[key] = list[slot].DeepClone();
                    }
                }

                var document = new JsonObject { ["format"] = ObservationFormat };
                foreach (
                    var field in new[]
                    {
                        "sdk",
                        "sdkVersion",
                        "contract",
                        "contractCommit",
                        "runtime",
                    }
                )
                {
                    if (identity.At(field) is { } value)
                    {
                        document[field] = value.DeepClone();
                    }
                }

                document["mode"] = pass;
                document["client"] = "async";
                document["observations"] = map;
                documents.Add(new ObservationDocument(pass, slot, document));
            }
        }

        var observationPaths = new List<string>();
        foreach (var document in documents)
        {
            var path = ObservationPath(resultsPath, document.Pass, document.Slot);
            File.WriteAllText(
                path,
                document.Document.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
                    + "\n"
            );
            observationPaths.Add(path);
        }

        if (documents.Count > 0 && ProcessLaunch.Python is null)
        {
            return new WriteOutcome(null, true, string.Join(", ", observationPaths));
        }

        var checkedResults = new List<JsonObject>();
        foreach (var document in documents)
        {
            var observationPath = ObservationPath(resultsPath, document.Pass, document.Slot);
            var checkedPath = CheckedPath(resultsPath, document.Pass, document.Slot);
            if (File.Exists(checkedPath))
            {
                File.Delete(checkedPath);
            }

            var check = await RunPythonAsync([
                    Path.Combine(Corpus.ConformanceDir, "tools", "check_observations.py"),
                    observationPath,
                    "--language",
                    Corpus.Language,
                    "--output",
                    checkedPath,
                ])
                .ConfigureAwait(false);
            if (check is null)
            {
                return new WriteOutcome(null, true, string.Join(", ", observationPaths));
            }

            if (!File.Exists(checkedPath))
            {
                throw new InvalidOperationException(
                    $"check_observations.py didn't write {checkedPath} (exit {check.Value.ExitCode}): {check.Value.Output}"
                );
            }

            if (JsonUtil.ReadFile(checkedPath).At("results") is JsonObject results)
            {
                checkedResults.Add(results);
            }
        }

        var finalResults = new Dictionary<string, RunResult>(StringComparer.Ordinal);
        foreach (var (key, result) in sideResults)
        {
            finalResults[key] = result;
        }

        foreach (var results in checkedResults)
        {
            foreach (var (key, entry) in results.Entries())
            {
                var incoming = RunResult.FromJson(entry);
                finalResults[key] = RunResult.Merge(
                    finalResults.TryGetValue(key, out var earlier) ? earlier : null,
                    incoming
                );
            }
        }

        var output = Identity();
        var resultsNode = new JsonObject();
        foreach (
            var (key, result) in finalResults.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        )
        {
            resultsNode[key] = result.ToJson();
        }

        output["results"] = resultsNode;
        File.WriteAllText(
            resultsPath,
            output.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n"
        );
        return new WriteOutcome(resultsPath, false, string.Join(", ", observationPaths));
    }

    private static async Task<(int ExitCode, string Output)?> RunPythonAsync(
        IEnumerable<string> arguments
    )
    {
        if (ProcessLaunch.Python is not { } python)
        {
            return null;
        }

        var info = ProcessLaunch.Info(python, arguments, redirect: true);
        try
        {
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await Task.Run(process.WaitForExit).ConfigureAwait(false);
            return (
                process.ExitCode,
                await output.ConfigureAwait(false) + await error.ConfigureAwait(false)
            );
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Runs <c>check_results.py</c> on a results file; returns its exit code and output, or null without python3.</summary>
    internal static async Task<(int ExitCode, string Output)?> CheckAsync(
        string path,
        bool socketPass
    )
    {
        var arguments = new[]
        {
            Path.Combine(Corpus.ConformanceDir, "tools", "check_results.py"),
            path,
            "--language",
            Corpus.Language,
            "--skips",
            Corpus.SkipsPath,
            "--sdk-version",
            SdkVersion(),
            "--contract",
            ContractTag(),
        };
        return await RunPythonAsync(arguments.Concat(socketPass ? ["--socket-pass"] : []))
            .ConfigureAwait(false);
    }
}
