using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Collects the result of every scenario and case of a run, and writes the results file (CONTRACT.md, "Runners").</summary>
internal static class ConformanceResults
{
    private static readonly ConcurrentDictionary<string, RunResult> Results = new(
        StringComparer.Ordinal
    );

#if ALSOASKED_NETSTANDARD_BUILD
    internal const string Framework = "netstandard2.0";
    private const string BuildNote = " (netstandard2.0 build)";
#else
    internal const string Framework = "net10.0";
    private const string BuildNote = "";
#endif

    internal static int Count => Results.Count;

    internal static void Record(string key, RunResult outcome) =>
        Results.AddOrUpdate(key, outcome, (_, earlier) => RunResult.Merge(earlier, outcome));

    internal static bool AnySocket => Results.Values.Any(result => result.Pass.Contains("socket"));

    internal static string SdkVersion()
    {
        var informational = typeof(AlsoAskedClient)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? "0.0.0";
        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informational : informational.Substring(0, plus);
    }

    internal static string OutputPath() =>
        Environment.GetEnvironmentVariable("ALSOASKED_CONFORMANCE_RESULTS") is { Length: > 0 } given
            ? Path.GetFullPath(given)
            : Path.Combine(Corpus.Root, "artifacts", $"conformance-{Framework}.json");

    private static string? Git(params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(Corpus.ConformanceDir);
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    internal static string ContractTag() =>
        Git("describe", "--tags", "--exact-match") ?? "contract-v1.1.19";

    /// <summary>Writes the results file and returns its path.</summary>
    internal static string Write()
    {
        var results = new JsonObject();
        foreach (var (key, outcome) in Results.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            results[key] = outcome.ToJson();
        }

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
        root["results"] = results;
        var path = OutputPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n"
        );
        return path;
    }

    /// <summary>Runs <c>check_results.py</c> on a results file; returns its exit code and output, or null without python3.</summary>
    internal static async Task<(int ExitCode, string Output)?> CheckAsync(
        string path,
        bool socketPass
    )
    {
        var info = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        var arguments = new[]
        {
            Path.Combine(Corpus.ConformanceDir, "tools", "check_results.py"),
            path,
            "--language",
            Corpus.Language,
            "--skips",
            Path.Combine(Corpus.Root, "conformance-skips.json"),
            "--sdk-version",
            SdkVersion(),
            "--contract",
            ContractTag(),
        };
        foreach (var argument in arguments.Concat(socketPass ? ["--socket-pass"] : []))
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info)!;
            var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            var error = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            return (process.ExitCode, output + error);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
