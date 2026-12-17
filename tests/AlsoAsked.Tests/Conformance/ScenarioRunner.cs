using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Drives one scenario in process (virtual time) or through the mock server and records its raw observation.</summary>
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
        "loggerCalled",
    ];

    internal static async Task<ScenarioRun> RunAsync(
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
            var onlyConstruct = new JsonObject
            {
                ["kind"] = "scenario",
                ["pass"] = "in-process",
                ["construct"] = ObserveConstruct(setup, construct),
                ["requests"] = new JsonArray(),
            };
            return new ScenarioRun(onlyConstruct, UnknownExpectations(expected));
        }

        JsonObject? constructObservation = null;
        if (construct is not null)
        {
            constructObservation = ObserveConstruct(setup, construct);
            if (construct.Has("error"))
            {
                var constructError = new JsonObject
                {
                    ["kind"] = "scenario",
                    ["pass"] = setup.PassName,
                    ["construct"] = constructObservation,
                };
                if (!setup.Socket)
                {
                    constructError["requests"] = new JsonArray();
                }

                return new ScenarioRun(constructError, UnknownExpectations(expected));
            }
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
                setup.Seams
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

        var (client, logger) = ClientFactory.Build(
            scenario,
            setup.Placeholders,
            setup.Seams,
            injected
        );
        var played = await PlayStepsAsync(setup, client, outcomes).ConfigureAwait(false);
        var observation = new JsonObject
        {
            ["kind"] = "scenario",
            ["pass"] = setup.PassName,
            ["steps"] = ObserveSteps(played, expected),
            ["startedAt"] = played.StartMono / 1000,
            ["elapsed"] = played.Elapsed,
            ["realTime"] = played.RealSeconds,
            ["keysAsked"] = setup.KeySeam.Asked,
        };
        if (expected.Has("loggerCalled"))
        {
            observation["loggerCalled"] = logger?.Called ?? false;
        }
        if (constructObservation is not null)
        {
            observation["construct"] = constructObservation;
        }

        if (fake is not null)
        {
            observation["requests"] = RequestsJson(fake.Log);
        }

        var problems = new List<string>(UnknownExpectations(expected));
        problems.AddRange(played.Problems);
        if (fake is not null)
        {
            problems.AddRange(HeaderBindingFailures(scenario, played.Steps, fake.Log));
        }

        if (setup.SessionId is not null && server is not null)
        {
            var verdict = await server.VerdictAsync(setup.SessionId).ConfigureAwait(false);
            observation["server"] = new JsonObject
            {
                ["failures"] = ArrayOrEmpty(verdict.At("failures")),
                ["unconsumed"] = ArrayOrEmpty(verdict.At("unconsumed")),
                ["unchecked"] = ArrayOrEmpty(verdict.At("unchecked")),
            };
            if (expected.Has("proxySawConnect"))
            {
                var connects = await server.ConnectsAsync(clear: false).ConfigureAwait(false);
                observation["proxySawConnect"] = connects.At("connects").Items().Any();
            }
        }

        return new ScenarioRun(observation, problems);
    }

    private static JsonNode ArrayOrEmpty(JsonNode? node) => node?.DeepClone() ?? new JsonArray();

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
            (clockSpec.At("sleepOverrun").Num() ?? 0) * 1000,
            realExplicitTimers: socket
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
            Time = clock,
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

    private static JsonObject ObserveConstruct(Setup setup, JsonNode expected)
    {
        ClientConfig? resolved = null;
        setup.Seams.Probe = new ConfigProbe(config => resolved = config);
        object? outcome;
        try
        {
            (outcome, _) = ClientFactory.Build(
                setup.Scenario,
                setup.Placeholders,
                setup.Seams,
                null
            );
        }
        catch (Exception error)
        {
            outcome = error;
        }
        finally
        {
            setup.Seams.Probe = null;
        }

        if (outcome is Exception failure)
        {
            return Observations.Error(failure, expected);
        }

        if (expected.Has("error"))
        {
            return new JsonObject { ["kind"] = "value", ["type"] = Observations.TypeName(outcome) };
        }

        var client = (AlsoAskedClient)outcome!;
        var value = new JsonObject
        {
            ["environment"] = client.Environment,
            ["baseUrl"] = resolved?.BaseUrl,
            ["defaults"] = resolved is null ? null : DefaultsDump(resolved, setup.Seams),
        };
        var observation = new JsonObject
        {
            ["kind"] = "value",
            ["type"] = Observations.TypeName(client),
            ["value"] = value,
        };
        if (expected.At("secretsAbsent").Bool() == true)
        {
            observation["strings"] = Observations.Strings(Observations.StringForms(client));
        }

        if (expected.Has("stringFormsOmit"))
        {
            observation["displayStrings"] = Observations.Strings(Observations.DisplayForms(client));
        }

        return observation;
    }

    /// <summary>
    /// The resolved options of the client the runner built (CONTRACT.md, "Runners"): what its constructor resolved,
    /// read from the configuration it handed the probe, and the limits it runs with. Durations are in seconds.
    /// </summary>
    private static JsonObject DefaultsDump(ClientConfig config, Seams seams) =>
        new()
        {
            ["requestTimeout"] = config.RequestTimeout / 1000,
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

    private static JsonObject ObserveSteps(Played played, JsonNode expected)
    {
        var steps = new JsonObject();
        foreach (var (id, outcome) in played.Steps)
        {
            var cancelled =
                played.Sources.TryGetValue(id, out var source) && source.IsCancellationRequested;
            steps[id] = Observations.Outcome(outcome, expected.At("steps").At(id), cancelled);
        }

        return steps;
    }

    private static List<string> UnknownExpectations(JsonNode expected) =>
        [
            .. expected
                .Entries()
                .Where(pair => !ExpectKeys.Contains(pair.Key))
                .Select(pair => $"unknown expectation {pair.Key}"),
        ];

    private static JsonArray RequestsJson(IEnumerable<LoggedRequest> log)
    {
        var requests = new JsonArray();
        foreach (var entry in log)
        {
            requests.Add(
                new JsonObject
                {
                    ["exchange"] = entry.Exchange,
                    ["method"] = entry.Method,
                    ["path"] = entry.Path,
                    ["urlPath"] = entry.UrlPath,
                    ["query"] = Pairs(entry.Query),
                    ["headers"] = Pairs(entry.Headers),
                    ["body"] = entry.Body?.DeepClone(),
                    ["bodyPresent"] = entry.BodyPresent,
                    ["timeToHeaders"] = NumberOrNull(entry.TimeToHeaders),
                    ["at"] = entry.At,
                    ["laneStartedAt"] = NumberOrNull(entry.LaneStartedAt),
                }
            );
        }

        return requests;
    }

    private static JsonNode? NumberOrNull(double? value) =>
        value is { } number ? JsonValue.Create(number) : null;

    private static JsonArray Pairs(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        var array = new JsonArray();
        foreach (var (name, value) in pairs)
        {
            array.Add(new JsonArray(name, value));
        }

        return array;
    }

    private static List<string> HeaderBindingFailures(
        JsonNode scenario,
        IReadOnlyDictionary<string, object?> steps,
        IReadOnlyList<LoggedRequest> log
    )
    {
        var failures = new List<string>();
        foreach (var exchange in scenario.At("exchanges").Items())
        {
            var required = exchange.At("request").At("headers").At("required");
            foreach (var (name, wanted) in required.Entries())
            {
                if (wanted is not JsonObject binding || !binding.ContainsKey("$ref"))
                {
                    continue;
                }

                var reference = binding["$ref"].Str() ?? string.Empty;
                var id = exchange.At("id").Str();
                var request = log.FirstOrDefault(item => item.Exchange == id);
                if (request is null)
                {
                    continue;
                }

                var values = request
                    .Headers.Where(pair =>
                        string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)
                    )
                    .Select(pair => pair.Value)
                    .ToList();
                if (values.Count > 1)
                {
                    continue;
                }

                object? resolved;
                try
                {
                    resolved = StepCaller.Reference(reference, steps);
                }
                catch (BindingException error)
                {
                    failures.Add($"header {name} binding {reference} unresolved: {error.Message}");
                    continue;
                }

                if (resolved is null)
                {
                    failures.Add($"header {name} binding {reference} is null");
                    continue;
                }

                var expected =
                    resolved as string
                    ?? Convert.ToString(resolved, CultureInfo.InvariantCulture)
                    ?? throw new InvalidOperationException(
                        $"binding {reference} has no string form for header {name}"
                    );
                var actual = values.FirstOrDefault();
                if (actual != expected)
                {
                    failures.Add($"header {name} {actual} != binding {reference}");
                }
            }
        }

        return failures;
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
