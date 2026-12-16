using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>
/// The shared SDK conformance scenarios (CONTRACT.md, "Scenarios"): every scenario and case in process on virtual
/// time, then through the mock server, the webhook vectors, and the check of the results file.
/// </summary>
[TestCaseOrderer(typeof(ResultsLastOrderer))]
public sealed class ConformanceTests
{
    private const string Missing = "<conformance fixtures missing>";

    private static readonly string[] VectorForms = ["raw", "stream"];

    private static readonly Lazy<Dictionary<string, string>> Skips = new(LoadSkips);

    public static TheoryData<string> InProcessKeys() => Keys(socket: false);

    public static TheoryData<string> SocketKeys() => Keys(socket: true);

    public static TheoryData<string> VectorKeys()
    {
        var data = new TheoryData<string>();
        if (!Corpus.Present)
        {
            data.Add(Missing);
            return data;
        }

        var directory = Path.Combine(Corpus.ConformanceDir, "webhooks", "vectors");
        foreach (
            var name in Directory
                .EnumerateFiles(directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .OrderBy(name => name, StringComparer.Ordinal)
        )
        {
            var vector = Corpus.LoadVector(name!);
            if (
                Skips.Value.ContainsKey(VectorKey(name!))
                || (
                    vector.Has("onlyFor")
                    && !Corpus.AppliesToLanguage(vector.At("onlyFor").Strings().ToList())
                )
            )
            {
                continue;
            }

            var forms = vector.At("forms").Strings().ToList();
            foreach (var form in VectorForms.Where(forms.Contains))
            {
                data.Add($"{name}|{form}");
            }
        }

        return data;
    }

    private static bool VectorHasForm(string name, string form) =>
        Corpus.LoadVector(name).At("forms").Strings().Contains(form);

    private static TheoryData<string> Keys(bool socket)
    {
        var data = new TheoryData<string>();
        if (!Corpus.Present)
        {
            data.Add(Missing);
            return data;
        }

        foreach (
            var entry in Corpus.Manifest.Where(entry => Corpus.AppliesToLanguage(entry.OnlyFor))
        )
        {
            if (!Applies(entry, socket))
            {
                continue;
            }

            if (entry.Cases.Count == 0)
            {
                data.Add(entry.Id);
            }

            foreach (
                var caseEntry in entry.Cases.Where(item => Corpus.AppliesToLanguage(item.OnlyFor))
            )
            {
                data.Add($"{entry.Id}#{caseEntry.Name}");
            }
        }

        return data;
    }

    private static bool Applies(ManifestEntry entry, bool socket)
    {
        var wireOnly = entry.Tags.Contains("wire-only");
        return socket
            ? !(entry.Tags.Contains("in-process") || entry.Tags.Contains("local"))
            : !wireOnly;
    }

    private static Dictionary<string, string> LoadSkips()
    {
        var path = Corpus.SkipsPath;
        return JsonUtil
            .ReadFile(path)
            .Items()
            .ToDictionary(
                item => item.At("id").Str()!,
                item => item.At("reason").Str() ?? string.Empty,
                StringComparer.Ordinal
            );
    }

    private static void RequireFixtures()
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

    [Fact]
    public void ConformanceDirectoryHasEveryScenarioOfTheManifest()
    {
        RequireFixtures();
        Assert.NotEmpty(Corpus.Manifest);
        Assert.Equal(Corpus.Manifest.Count, Corpus.ExpandedScenarioFiles());
        foreach (var entry in Corpus.Manifest)
        {
            Assert.True(
                File.Exists(Path.Combine(Corpus.ConformanceDir, entry.File)),
                $"{entry.Id}: {entry.File} is missing."
            );
        }
    }

    [Fact]
    public void MissingVectorResultsDoNotDependOnTheInProcessPass()
    {
        Assert.True(VectorResultMissing("webhook-vector/missing-for-test"));
    }

    [Theory]
    [MemberData(nameof(InProcessKeys))]
    public async Task ScenarioInProcess(string key)
    {
        if (!ConformanceFixture.InProcessWanted)
        {
            Assert.Skip("ALSOASKED_PASSES leaves out the in-process pass.");
        }

        await RunScenarioAsync(key, socket: false);
    }

    [Theory]
    [MemberData(nameof(SocketKeys))]
    public async Task ScenarioThroughMockServer(string key)
    {
        if (!ConformanceFixture.SocketWanted)
        {
            Assert.Skip("ALSOASKED_PASSES leaves out the socket pass.");
        }

        RequireFixtures();
        if (!ConformanceFixture.PythonAvailable())
        {
            const string NoPython = "python3 isn't available, and the mock server needs it.";
            if (Corpus.InCi)
            {
                Assert.Fail(NoPython);
            }

            Assert.Skip(NoPython);
        }

        await RunScenarioAsync(key, socket: true);
    }

    /// <summary>
    /// Runs every scenario and case of the passes this run covers that has no result yet. The scenario tests record
    /// theirs, but nothing about test scheduling (cores, parallelism, order) may let the contract check see a partial
    /// set, so the check test fills any gap itself first; a scenario that fails here fails the check, not this step.
    /// </summary>
    private static async Task RecordMissingResultsAsync()
    {
        foreach (var name in Corpus.VectorNames)
        {
            var resultKey = VectorKey(name);
            if (Skips.Value.TryGetValue(resultKey, out var skipped))
            {
                ConformanceResults.Record(resultKey, new RunResult("skipped", [], skipped));
            }
            else if (VectorResultMissing(resultKey))
            {
                foreach (var form in VectorForms.Where(form => VectorHasForm(name, form)))
                {
                    try
                    {
                        await RunVectorAsync($"{name}|{form}");
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        // The failure is recorded under the vector's key; the check reports it.
                    }
                }
            }
        }

        var passes = new List<(bool Socket, string Name, bool Wanted)>
        {
            (false, "in-process", ConformanceFixture.InProcessWanted),
            (
                true,
                "socket",
                ConformanceFixture.SocketWanted && ConformanceFixture.PythonAvailable()
            ),
        };
        foreach (var (socket, name, wanted) in passes.Where(pass => pass.Wanted))
        {
            foreach (var row in Keys(socket))
            {
                var key = row.Data;
                if (!ConformanceResults.Has(key, name))
                {
                    try
                    {
                        await RunScenarioAsync(key, socket);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        // The result is recorded before the assertion that failed; the check reports it.
                    }
                }
            }
        }
    }

    private static async Task RunScenarioAsync(string key, bool socket)
    {
        RequireFixtures();
        var id = key.Split('#')[0];
        var caseName = key.IndexOf('#') >= 0 ? key.Substring(key.IndexOf('#') + 1) : null;
        var pass = socket ? "socket" : "in-process";
        var entry = Corpus.Manifest.Single(item => item.Id == id);
        var caseEntry = entry.Cases.FirstOrDefault(item => item.Name == caseName);
        if (Skips.Value.TryGetValue(key, out var skipped))
        {
            ConformanceResults.Record(key, new RunResult("skipped", [], skipped));
            Assert.Skip(skipped);
        }

        // A runtime condition leaves out only the passes the manifest's conditions give it (the socket pass): the
        // in-process pass of every scenario, and every pass of a negative control, always runs.
        if (Corpus.LeftOutPasses(entry, caseEntry).TryGetValue(pass, out var leftOut))
        {
            ConformanceResults.Record(key, RunResult.LeftOut(pass, leftOut));
            return;
        }

        var server = socket ? await ConformanceFixture.ServerAsync().ConfigureAwait(false) : null;
        RunResult outcome;
        try
        {
            outcome = await ScenarioRunner
                .RunAsync(id, caseName, socket, server)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is not Xunit.Sdk.XunitException)
        {
            outcome = new RunResult(
                "failed",
                [pass],
                $"the runner threw {error.GetType().Name}: {error.Message}"
            );
            TestContext.Current.SendDiagnosticMessage(error.ToString());
        }

        ConformanceResults.Record(key, outcome);
        if (entry.Tags.Contains("negative-control"))
        {
            // A negative control proves the runner can fail: it must fail, and say what differed.
            Assert.True(
                outcome.Failed,
                $"{key} is a negative control and must fail, but it passed."
            );
            Assert.False(string.IsNullOrEmpty(outcome.Reason), $"{key} failed without a reason.");
            return;
        }

        Assert.True(!outcome.Failed, $"{key} ({pass}): {outcome.Reason}");
    }

    private static string VectorKey(string name) => "webhook-vector/" + name;

    internal static bool VectorResultMissing(string key) =>
        !ConformanceResults.Has(key, "in-process");

    [Theory]
    [MemberData(nameof(VectorKeys))]
    public Task WebhookVector(string key) => RunVectorAsync(key);

    private static async Task RunVectorAsync(string key)
    {
        RequireFixtures();
        var resultKey = VectorKey(key.Split('|')[0]);
        try
        {
            await CheckVectorAsync(key);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ConformanceResults.Record(
                resultKey,
                new RunResult("failed", ["in-process"], $"{key}: {error.Message}")
            );
            throw;
        }

        ConformanceResults.Record(resultKey, new RunResult("passed", ["in-process"]));
    }

    private static async Task CheckVectorAsync(string key)
    {
        var parts = key.Split('|');
        var vector = Corpus.LoadVector(parts[0]);
        var outcome = await VectorRunner.RunAsync(vector, parts[1]);
        var expected = vector.At("expect")!;
        var unknown = expected
            .Entries()
            .Select(pair => pair.Key)
            .Where(name => name is not ("event" or "error"))
            .ToList();
        Assert.True(unknown.Count == 0, $"{key}: unknown expectation {string.Join(", ", unknown)}");
        if (expected.Has("event"))
        {
            var value = outcome.Value;
            Assert.False(value is Exception, $"{key}: {(value as Exception)?.Message}");
            Assert.Empty(Matcher.Missing(Normaliser.Value(value), expected.At("event"), "event"));
            return;
        }

        var error = Assert.IsAssignableFrom<Exception>(outcome.Value);
        var wanted = expected.At("error")!;
        var signingKey = VectorRunner.Key(vector);
        string[] secrets = signingKey.Trim().Length > 0 ? [signingKey] : [];
        var failures = OutcomeChecker.CheckError(
            key,
            error,
            wanted,
            new Dictionary<string, string>(),
            secrets
        );
        if (vector.At("reads").At("maxChunksRead").Num() is { } maxChunks)
        {
            if (outcome.ChunksRead > maxChunks)
            {
                failures.Add($"{key}: read {outcome.ChunksRead} chunks, over {maxChunks}");
            }
        }

        if (outcome.SynchronousRead)
        {
            failures.Add($"{key}: the body was read synchronously");
        }

        if (
            secrets.Length > 0
            && wanted.At("secretsAbsent").Bool() != true
            && OutcomeChecker.LeakedSecret(secrets, OutcomeChecker.SecretForms(error)) is not null
        )
        {
            failures.Add($"{key}: the signing key appears in the error's forms");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task ResultsFileSatisfiesTheContractCheck()
    {
        RequireFixtures();
        await RecordMissingResultsAsync();
        if (ConformanceResults.Count == 0)
        {
            Assert.Skip("No scenario ran, so there are no results to write.");
        }

        var path = ConformanceResults.Write();
        var socketPass = ConformanceFixture.SocketRan || ConformanceResults.AnySocket;
        var check = await ConformanceResults.CheckAsync(path, socketPass);
        if (check is null)
        {
            var missing =
                $"python3 isn't available to run check_results.py; the results are in {path}.";
            if (Corpus.InCi)
            {
                Assert.Fail(missing);
            }

            Assert.Skip(missing);
        }

        Assert.True(
            check.Value.ExitCode == 0,
            $"check_results.py failed on {path}:\n{check.Value.Output}"
        );
    }
}
