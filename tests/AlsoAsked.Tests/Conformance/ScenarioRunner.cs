using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Runs one scenario in process (virtual time) or through the mock server, and returns its result entry.</summary>
internal static class ScenarioRunner
{
    private static readonly Dictionary<string, string> InProcessPlaceholders = new(
        StringComparer.Ordinal
    )
    {
        ["$mockBaseUrl"] = "http://127.0.0.1/s/inprocess/v1.1",
        ["$mockSessionUrl"] = "http://127.0.0.1/s/inprocess",
        ["$closedPortBaseUrl"] = "http://127.0.0.1:1/v1.1",
        ["$redirectTargetUrl"] = "http://localhost/r/inprocess/v1.1/account",
        ["$mockProxyUrl"] = "http://127.0.0.1",
    };

    private static readonly string[] ExpectKeys =
    [
        "steps",
        "elapsed",
        "construct",
        "distinctIdempotencyKeys",
        "distinctSteps",
        "proxySawConnect",
        "realTime",
    ];

    internal static async Task<RunResult> RunAsync(
        string scenarioId,
        string? caseName,
        bool socket,
        MockServer? server
    )
    {
        var setup = await OpenSetupAsync(scenarioId, caseName, socket, server)
            .ConfigureAwait(false);
        var scenario = setup.Scenario;
        var expected = setup.Expected;
        var construct = expected.At("construct");
        var steps = scenario.At("steps").Items().ToList();
        if (construct is not null && steps.Count == 0)
        {
            return RunResult.FromFailures(ConstructFailures(setup, construct), "in-process");
        }

        var constructProblems = construct is null ? [] : ConstructFailures(setup, construct);
        if (construct.Has("error"))
        {
            return RunResult.FromFailures(constructProblems, setup.PassName);
        }

        using var injected = setup.Socket ? ClientFactory.InjectedClient(scenario) : null;
        var outcomes = new Dictionary<string, object?>(StringComparer.Ordinal);
        InProcessTransport? fake = null;
        if (!setup.Socket)
        {
            fake = new InProcessTransport(
                scenario,
                setup.Clock,
                BasePathOf(setup.BaseUrl),
                Corpus.ApiKeyOf(scenario),
                setup.Seams,
                outcomes,
                setup.Placeholders
            );
            setup.Seams.Transport =
                scenario.At("client").At("options").At("httpClient").Str() == "marker-header"
                    ? new MarkerHeader.Transport(fake)
                    : fake;
        }

        if (expected.Has("proxySawConnect") && server is not null)
        {
            await server.ConnectsAsync(clear: true).ConfigureAwait(false);
        }

        using var client = ClientFactory.Build(scenario, setup.Placeholders, setup.Seams, injected);
        var played = await PlayStepsAsync(setup, client, outcomes).ConfigureAwait(false);
        var failures = new List<string>(constructProblems);
        failures.AddRange(setup.KeySeam.Failures());
        failures.AddRange(CheckPlayed(setup, played, fake));
        if (fake is not null)
        {
            failures.AddRange(CheckFake(fake));
        }

        if (setup.SessionId is not null && server is not null)
        {
            failures.AddRange(
                await CheckServerAsync(server, setup.SessionId).ConfigureAwait(false)
            );
            if (expected.Has("proxySawConnect"))
            {
                var connects = await server.ConnectsAsync(clear: false).ConfigureAwait(false);
                Xunit.TestContext.Current.SendDiagnosticMessage(
                    $"{scenarioId}: the proxy saw {connects.At("connects").Items().Count()} CONNECT line(s)"
                );
            }
        }

        var outcome = RunResult.FromFailures(failures, setup.PassName);
        if (failures.Count == 0 && fake is not null)
        {
            outcome.Trace = TraceOf(fake, played);
        }

        return outcome;
    }

    private static string BasePathOf(string baseUrl)
    {
        var path = new Uri(baseUrl, UriKind.Absolute).AbsolutePath;
        return path.EndsWith('/') ? path.Substring(0, path.Length - 1) : path;
    }

    private static Func<double> Sequence(IReadOnlyList<double> values)
    {
        var index = 0;
        return () => values.Count == 0 ? 0 : values[Math.Min(index++, values.Count - 1)];
    }

    private static async Task<Setup> OpenSetupAsync(
        string scenarioId,
        string? caseName,
        bool socket,
        MockServer? server
    )
    {
        var scenario = Corpus.LoadScenario(scenarioId, caseName);
        var spec = scenario.At("client");
        var clockSpec = scenario.At("clock");
        var clock = new VirtualClock(
            clockSpec.At("start").Str() is { } start
                ? Corpus.ParseTime(start)
                : Corpus.DefaultClockStart,
            clockSpec.At("serverOffset").Num() ?? 0,
            (clockSpec.At("sleepOverrun").Num() ?? 0) * 1000
        );
        IReadOnlyDictionary<string, string> placeholders = InProcessPlaceholders;
        string? sessionId = null;
        if (socket && server is not null)
        {
            var timeScale = scenario.At("tags").Strings().Contains("wire-only") ? 1 : 0.01;
            var created = await server
                .CreateSessionAsync(scenarioId, caseName, timeScale)
                .ConfigureAwait(false);
            sessionId = created.At("id").Str();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in created.At("placeholders").Entries())
            {
                map[name] = value.Str()!;
            }

            map["$closedPortBaseUrl"] = await server.ClosedPortAsync().ConfigureAwait(false);
            placeholders = map;
            if (!spec.At("options").Has("baseUrl") && !spec.At("env").Has("ALSOASKED_BASE_URL"))
            {
                var clientNode = (JsonObject)scenario["client"]!;
                if (clientNode["options"] is not JsonObject options)
                {
                    options = [];
                    clientNode["options"] = options;
                }

                options["baseUrl"] = created.At("baseUrl").Str();
            }
        }

        var keys = scenario.Has("keys") ? scenario.At("keys").Strings().ToList() : null;
        var keySeam = new KeySeam(keys);
        var baseUrl = ClientFactory.ReplacePlaceholders(
            scenario.At("client").At("options").At("baseUrl").Str() ?? placeholders["$mockBaseUrl"],
            placeholders
        );
        var seams = new Seams
        {
            Now = () => clock.WallTime,
            Monotonic = () => clock.Mono,
            Sleep = clock.Sleep,
            Random = Sequence(
                scenario.At("random").Items().Select(item => item.Num() ?? 0).ToList()
            ),
            NewKey = keySeam.Next,
        };
        if (
            scenario.At("client").At("seams").At("bodyInactivityLimit").SecondsToMilliseconds() is
            { } limit
        )
        {
            seams.BodyInactivityLimit = limit;
        }

        return new Setup(
            scenario,
            scenario.At("expect")!,
            clock,
            placeholders,
            sessionId,
            socket ? "socket" : "in-process",
            socket,
            keySeam,
            baseUrl,
            seams
        );
    }

    private static List<string> ConstructFailures(Setup setup, JsonNode expected)
    {
        var failures = new List<string>();
        ClientConfig? resolved = null;
        setup.Seams.Probe = new ConfigProbe(config => resolved = config);
        AlsoAskedClient client;
        try
        {
            client = ClientFactory.Build(setup.Scenario, setup.Placeholders, setup.Seams, null);
        }
        catch (Exception error) when (error is AlsoAskedException)
        {
            if (!expected.Has("error"))
            {
                return [$"c1: unexpected error {error.GetType().Name}: {error.Message}"];
            }

            return OutcomeChecker.CheckError(
                "c1",
                error,
                expected.At("error")!,
                new Dictionary<string, string>(),
                Corpus.SecretsOf(setup.Scenario)
            );
        }
        finally
        {
            setup.Seams.Probe = null;
        }

        using (client)
        {
            if (expected.Has("error"))
            {
                return ["c1: expected error, construction succeeded"];
            }

            var value = new JsonObject
            {
                ["environment"] = client.Environment,
                ["baseUrl"] = resolved?.BaseUrl,
                ["defaults"] = resolved is null ? null : DefaultsDump(resolved, setup.Seams),
            };
            failures.AddRange(Matcher.Missing(value, expected.At("value"), "construct"));
            if (
                expected.At("secretsAbsent").Bool() == true
                && OutcomeChecker.LeakedSecret(
                    Corpus.SecretsOf(setup.Scenario),
                    OutcomeChecker.SecretForms(client)
                )
                    is not null
            )
            {
                failures.Add("secretsAbsent a secret appears in the client");
            }
        }

        return failures;
    }

    /// <summary>
    /// The resolved options of the client the runner built (CONTRACT.md, "Runners"): what its constructor resolved,
    /// read from the configuration it handed the probe, and the limits it runs with. Durations are in seconds.
    /// </summary>
    private static JsonObject DefaultsDump(ClientConfig config, Seams seams) =>
        new()
        {
            ["requestTimeout"] = new JsonObject
            {
                ["synchronousPerformSearchPost"] = config.SyncPostRequestTimeout / 1000,
                ["other"] = config.OtherRequestTimeout / 1000,
            },
            ["maxRetries"] = config.MaxRetries,
            ["maxRetryWait"] = config.MaxRetryWait / 1000,
            ["waitTimeout"] = config.WaitTimeout / 1000,
            ["backoffBase"] = Defaults.BackoffBase / 1000,
            ["backoffCap"] = Defaults.BackoffCap / 1000,
            ["retryAfterJitter"] = new JsonArray(0, Defaults.RetryAfterJitter / 1000),
            ["conflictMinimumWait"] = Defaults.ConflictMinimumWait / 1000,
            ["conflictIntervalCap"] = Defaults.ConflictIntervalCap / 1000,
            ["startSearchConflictBudget"] = Defaults.StartSearchConflictBudget / 1000,
            ["bodyInactivityLimit"] = seams.BodyInactivityLimit / 1000,
            ["serverSynchronousWait"] = Defaults.ServerSynchronousWait / 1000,
            ["asyncFirstMargin"] = Defaults.AsyncFirstMargin / 1000,
            ["pollGaps"] = new JsonArray([
                .. Defaults.PollGaps.Select(gap => (JsonNode)(gap / 1000)),
            ]),
            ["pollInterval"] = Defaults.PollInterval / 1000,
            ["bodyExcerptLength"] = Defaults.BodyExcerptLimit,
            ["webhookMaxBodyBytes"] = Defaults.WebhookMaxBodyBytes,
            ["webhookTolerance"] = Defaults.WebhookToleranceSeconds,
            ["idempotencyKeyRetention"] = Defaults.IdempotencyKeyRetention / 1000,
            ["idempotencyKeyClaimTimeout"] = Defaults.IdempotencyKeyClaimTimeout / 1000,
            ["iterateSearchesCount"] = Defaults.IterateSearchesCount,
        };

    /// <summary>Runs the scenario's steps, one after the other, with the parallel calls of a step started together.</summary>
    private static async Task<Played> PlayStepsAsync(
        Setup setup,
        AlsoAskedClient client,
        Dictionary<string, object?> outcomes
    )
    {
        var clock = setup.Clock;
        var all = setup.Scenario.At("steps").Items().ToList();
        var cancels = all.Where(step => step.Has("cancel")).ToList();
        var sources = new Dictionary<string, CancellationTokenSource>(StringComparer.Ordinal);
        var problems = new List<string>();
        var startMono = clock.Mono;
        var watch = Stopwatch.StartNew();
        foreach (var step in all.Where(step => !step.Has("cancel")))
        {
            var calls = step.Has("parallel") ? step.At("parallel").Items().ToList() : [step];
            if (step.At("at").Num() is { } at)
            {
                var wait = (at * 1000) - clock.Mono;
                if (wait < -1e-6)
                {
                    problems.Add(
                        $"step {step.At("id").Str()} starts at {at}, before the previous step ended"
                    );
                }
                else
                {
                    clock.Advance(wait);
                }
            }

            var tokens = new Dictionary<string, CancellationToken>(StringComparer.Ordinal);
            foreach (
                var cancel in cancels.Where(cancel =>
                    calls.Any(call => call.At("id").Str() == cancel.At("cancel").Str())
                )
            )
            {
                var source = new CancellationTokenSource();
                var target = cancel.At("cancel").Str()!;
                sources[target] = source;
                tokens[target] = source.Token;
                clock.At((cancel.At("at").Num() ?? 0) * 1000, source.Cancel);
            }

            clock.WatchBounds(calls);
            var settled = await Task.WhenAll(
                    calls.Select(async call =>
                    {
                        var id = call.At("id").Str()!;
                        try
                        {
                            var token = tokens.GetValueOrDefault(id);
                            return (
                                id,
                                await StepCaller
                                    .CallAsync(
                                        call.At("call").Str()!,
                                        call.At("args"),
                                        client,
                                        outcomes,
                                        token
                                    )
                                    .ConfigureAwait(false)
                            );
                        }
                        catch (BindingException)
                        {
                            throw;
                        }
                        catch (Exception error)
                        {
                            return (id, (object?)error);
                        }
                    })
                )
                .ConfigureAwait(false);
            foreach (var (id, value) in settled)
            {
                outcomes[id] = value;
            }
        }

        return new Played(
            outcomes,
            sources,
            problems,
            (clock.Mono - startMono) / 1000,
            startMono,
            watch.Elapsed.TotalSeconds
        );
    }

    private static List<string> CheckPlayed(Setup setup, Played played, InProcessTransport? fake)
    {
        var expected = setup.Expected;
        var failures = new List<string>(played.Problems);
        foreach (var (key, _) in expected.Entries().Where(pair => !ExpectKeys.Contains(pair.Key)))
        {
            failures.Add($"unknown expectation {key}");
        }

        if (expected.At("realTime").At("max").Num() is { } ceiling && played.RealSeconds > ceiling)
        {
            failures.Add(
                $"the call took {played.RealSeconds:F2} real seconds, over the {ceiling} s ceiling"
            );
        }

        var distinct = expected.At("distinctIdempotencyKeys").Strings().ToList();
        if (distinct.Count > 0 && fake is not null)
        {
            var keys = fake
                .Exchanges.Where(item => distinct.Contains(item.Id))
                .Select(item => item.Key)
                .ToList();
            if (keys.Distinct().Count() != keys.Count)
            {
                failures.Add(
                    $"Idempotency-Key values of {string.Join(", ", distinct)} must all differ"
                );
            }
        }

        var distinctSteps = expected.At("distinctSteps").Strings().ToList();
        if (distinctSteps.Count > 0)
        {
            failures.AddRange(OutcomeChecker.CheckDistinctSteps(distinctSteps, played.Steps));
        }

        foreach (var (stepId, outcome) in expected.At("steps").Entries())
        {
            played.Steps.TryGetValue(stepId, out var actual);
            var cancelled =
                played.Sources.TryGetValue(stepId, out var source)
                && source.IsCancellationRequested;
            failures.AddRange(
                OutcomeChecker.Check(
                    stepId,
                    actual,
                    outcome!,
                    setup.Scenario,
                    new Dictionary<string, string>(),
                    cancelled
                )
            );
        }

        if (expected.Has("elapsed"))
        {
            var bounds = expected.At("elapsed");
            var minimum = bounds.At("min").Num() ?? 0;
            var maximum = bounds.At("max").Num() ?? double.PositiveInfinity;
            if (!(minimum - 1e-6 <= played.Elapsed && played.Elapsed <= maximum + 1e-6))
            {
                failures.Add($"elapsed {played.Elapsed} outside {bounds.Compact()}");
            }
        }

        return failures;
    }

    /// <summary>Checks the in-process transport: every scripted exchange was used, and each request matched its expectations.</summary>
    private static List<string> CheckFake(InProcessTransport fake)
    {
        var failures = new List<string>();
        // A cancelled step excuses neither an unconsumed reply nor an unexpected request (CONTRACT.md, "Runners").
        if (fake.Remaining > 0)
        {
            failures.Add($"unconsumed exchanges: {fake.Remaining}");
        }

        foreach (var exchange in fake.Exchanges)
        {
            failures.AddRange(exchange.Failures.Select(failure => $"{failure} ({exchange.Id})"));
        }

        failures.AddRange(fake.Unexpected.Select(item => $"unexpected request {item}"));
        return failures;
    }

    /// <summary>Asks the mock server for its verdict on the session: the wire-level checks it ran itself.</summary>
    private static string MoveExchangeId(string failure)
    {
        const string Prefix = "exchange ";
        var colon = failure.IndexOf(": ", StringComparison.Ordinal);
        return failure.StartsWith(Prefix, StringComparison.Ordinal) && colon > Prefix.Length
            ? $"{failure.Substring(colon + 2)} ({failure.Substring(Prefix.Length, colon - Prefix.Length)})"
            : failure;
    }

    private static async Task<List<string>> CheckServerAsync(MockServer server, string sessionId)
    {
        var verdict = await server.VerdictAsync(sessionId).ConfigureAwait(false);
        // The mock server opens a failure with "exchange x1: "; the runner moves the ID to the end so a reason opens with its key.
        var failures = verdict.At("failures").Strings().Select(MoveExchangeId).ToList();
        if (verdict.At("unconsumed").Items().Any())
        {
            failures.Add($"unconsumed {verdict.At("unconsumed").Compact()}");
        }

        var unverified = UnverifiedChecks(verdict);
        if (unverified.Count > 0)
        {
            failures.Add($"unchecked {string.Join(", ", unverified)}");
        }

        return failures;
    }

    /// <summary>The mock server's checks it could not perform, less the two documented allowances.</summary>
    internal static List<string> UnverifiedChecks(JsonNode verdict) =>
        verdict
            .At("unchecked")
            .Strings()
            .Where(item =>
                !(
                    item.Contains("the reset comes before it is read", StringComparison.Ordinal)
                    || item.Contains("(checked in process)", StringComparison.Ordinal)
                )
            )
            .ToList();

    /// <summary>The normalised trace of an in-process run: the requests with their virtual time, and each step's outcome.</summary>
    private static JsonObject TraceOf(InProcessTransport fake, Played played)
    {
        static double Round(double value) =>
            Math.Round(value * 100, MidpointRounding.AwayFromZero) / 100;
        var steps = new JsonObject();
        foreach (var (id, outcome) in played.Steps)
        {
            if (outcome is OperationCanceledException && played.Sources.ContainsKey(id))
            {
                steps[id] = new JsonObject { ["cancelled"] = true };
            }
            else if (outcome is Exception error)
            {
                var dump = Normaliser.Error(error);
                steps[id] = new JsonObject
                {
                    ["error"] = dump["class"].Str(),
                    ["retryable"] = dump["retryable"]?.DeepClone(),
                    ["attempts"] = dump["attempts"]?.DeepClone(),
                };
            }
            else
            {
                steps[id] = new JsonObject { ["ok"] = true };
            }
        }

        var requests = new JsonArray();
        foreach (var entry in fake.Log)
        {
            requests.Add(
                new JsonObject
                {
                    ["request"] = entry.Request,
                    ["at"] = Round((entry.Mono - (entry.Origin ?? played.StartMono)) / 1000),
                }
            );
        }

        return new JsonObject
        {
            ["elapsed"] = Round(played.Elapsed),
            ["requests"] = requests,
            ["steps"] = steps,
        };
    }

    /// <summary>What a scenario run needs before its first step: the scenario, its clock, placeholders and seams.</summary>
    private sealed record Setup(
        JsonObject Scenario,
        JsonNode Expected,
        VirtualClock Clock,
        IReadOnlyDictionary<string, string> Placeholders,
        string? SessionId,
        string PassName,
        bool Socket,
        KeySeam KeySeam,
        string BaseUrl,
        Seams Seams
    );

    /// <summary>What the steps produced: each step's value or error, and the time they took.</summary>
    private sealed record Played(
        Dictionary<string, object?> Steps,
        Dictionary<string, CancellationTokenSource> Sources,
        List<string> Problems,
        double Elapsed,
        double StartMono,
        double RealSeconds
    );
}
