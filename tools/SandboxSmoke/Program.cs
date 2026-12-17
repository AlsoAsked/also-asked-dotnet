using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tools.SandboxSmoke;

/// <summary>
/// The sandbox smoke suite, after the TypeScript repo's tests/package/sandbox-smoke.mjs. It reads the
/// rate-limit and credit thresholds first: below one it skips on a push and fails with <c>--release</c>. It asserts exact
/// request counts for <c>[server_error]</c>, <c>[unexpected_error]</c> and <c>[rate_limit]</c>, runs the replay, 402,
/// <c>[error]</c>, <c>[no_results]</c>, <c>[delay N]</c> and <c>[timeout]</c> cases, iterates a few pages, and deletes the
/// searches it created, and only those. It never prints response bodies and refuses any key but a sandbox key.
/// Usage: <c>SandboxSmoke [--release] [--allow-skip]</c> (a run on a tag, GITHUB_REF_TYPE=tag, counts as
/// <c>--release</c>), with the key in <c>ALSOASKED_API_KEY</c>;
/// <c>--allow-skip</c> makes a missing key a skip instead of a failure (never in a release).
/// </summary>
internal static class Program
{
    private const int MinCredits = 40;
    private const int MinRateRemaining = 40;
    private const int ExpectedAttempts = 3;
    private const string SandboxPrefix = "aa-sandbox-";
    private static readonly string[] Terms =
    [
        "alsoasked sandbox smoke",
        "when to plant broad beans",
    ];

    private static async Task<int> Main(string[] args)
    {
        var release =
            args.Contains("--release", StringComparer.Ordinal)
            || string.Equals(
                Environment.GetEnvironmentVariable("GITHUB_REF_TYPE"),
                "tag",
                StringComparison.Ordinal
            );
        var allowSkip = args.Contains("--allow-skip", StringComparer.Ordinal);
        var key = Environment.GetEnvironmentVariable("ALSOASKED_API_KEY");
        if (string.IsNullOrEmpty(key))
        {
            if (release || !allowSkip)
            {
                return Fail(
                    "ALSOASKED_API_KEY is required"
                        + (
                            release
                                ? " in a release verify job"
                                : "; pass --allow-skip to skip without it"
                        )
                );
            }

            Log("no sandbox key; skipping the smoke suite");
            return 0;
        }

        if (!key.StartsWith(SandboxPrefix, StringComparison.Ordinal))
        {
            return Fail(
                "ALSOASKED_API_KEY isn't a sandbox key; the smoke suite runs only against the sandbox"
            );
        }

        var created = new List<string>();
        var counter = new CountingHandler();
        using var http = new HttpClient(counter, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        try
        {
            return await RunAsync(key, release, counter, http, created);
        }
        catch (Exception error)
        {
            return Fail($"{error.GetType().Name}: {error.Message}");
        }
        finally
        {
            await DeleteAsync(key, http, created);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    private static void Log(string message) => Console.WriteLine(message);

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static AlsoAskedClient Client(
        string key,
        HttpClient http,
        int maxRetries = 2,
        TimeSpan? maxRetryWait = null
    ) =>
        new(
            key,
            new AlsoAskedClientOptions
            {
                Environment = ApiEnvironment.Sandbox,
                MaxRetries = maxRetries,
                MaxRetryWait = maxRetryWait ?? TimeSpan.FromSeconds(60),
                HttpClient = http,
            }
        );

    private static async Task<T> ExpectAsync<T>(Task call)
        where T : Exception
    {
        try
        {
            await call;
        }
        catch (T expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            throw new InvalidOperationException(
                $"expected {typeof(T).Name}, got {other.GetType().Name}",
                other
            );
        }

        throw new InvalidOperationException($"expected {typeof(T).Name}, but the call succeeded");
    }

    private static async Task<int> RunAsync(
        string key,
        bool release,
        CountingHandler counter,
        HttpClient http,
        List<string> created
    )
    {
        var client = Client(key, http);
        var account = await client.GetAccountAsync();
        var remaining = account.Meta.RateLimit?.Remaining ?? MinRateRemaining;
        Log(
            $"sandbox account reachable; credits={account.Credits.ToString(CultureInfo.InvariantCulture)} rate_remaining={remaining.ToString(CultureInfo.InvariantCulture)}"
        );
        if (account.Credits < MinCredits || remaining < MinRateRemaining)
        {
            var message =
                $"sandbox thresholds too low: credits={account.Credits} (need {MinCredits}), rate remaining={remaining} (need {MinRateRemaining})";
            if (release)
            {
                return Fail(message);
            }

            Log($"skipping: {message}");
            return 0;
        }

        // The sandbox finishes [timeout] 120 s after the POST, so it starts first and is waited for last, with headroom
        // for scheduling; the other checks run inside those 120 s.
        var slow = await client.StartSearchAsync(["[timeout]"]);
        created.Add(slow.Id);

        await ErrorTermsAsync(client, counter);
        await RateLimitTermsAsync(key, http, client, counter);
        await ReplayAsync(client, created);
        await InsufficientCreditsAsync(client, counter);
        foreach (var term in new[] { "[error]", "[no_results]", "[delay 1]" })
        {
            created.Add((await client.StartSearchAsync([term])).Id);
        }

        var seen = 0;
        await foreach (var unused in client.IterateSearchesAsync(count: 100))
        {
            seen++;
            if (seen >= 2)
            {
                break;
            }
        }

        var waited = await client.WaitForSearchAsync(
            slow.Id,
            new RequestOptions { WaitTimeout = TimeSpan.FromSeconds(150) }
        );
        Check(waited.IsComplete, "[timeout] eventually completes");

        Log("sandbox smoke suite passed");
        return 0;
    }

    private static async Task ErrorTermsAsync(AlsoAskedClient client, CountingHandler counter)
    {
        counter.Reset();
        var serverKey = client.NewIdempotencyKey();
        var server = await ExpectAsync<ServerException>(
            client.StartSearchAsync(
                ["[server_error]"],
                new SearchOptions { IdempotencyKey = serverKey }
            )
        );
        Check(server.IdempotencyKey == serverKey, "[server_error] carries the key");
        Check(
            counter.Count == ExpectedAttempts,
            $"[server_error] sent {counter.Count} requests, expected {ExpectedAttempts}"
        );

        counter.Reset();
        var unknownKey = client.NewIdempotencyKey();
        var unknown = await ExpectAsync<SearchOutcomeUnknownException>(
            client.StartSearchAsync(
                ["[unexpected_error]"],
                new SearchOptions { IdempotencyKey = unknownKey }
            )
        );
        Check(unknown.IdempotencyKey == unknownKey, "[unexpected_error] carries the key");
        Check(
            counter.Count == ExpectedAttempts,
            $"[unexpected_error] sent {counter.Count} requests, expected {ExpectedAttempts}"
        );
    }

    private static async Task RateLimitTermsAsync(
        string key,
        HttpClient http,
        AlsoAskedClient client,
        CountingHandler counter
    )
    {
        counter.Reset();
        await ExpectAsync<RateLimitException>(client.StartSearchAsync(["[rate_limit]"]));
        Check(
            counter.Count == ExpectedAttempts,
            $"[rate_limit] sent {counter.Count} requests, expected {ExpectedAttempts}"
        );

        // Never a maxRetryWait just under 10 s: the delay comes from two one-second dates and can be 9 s.
        foreach (
            var (name, retries, wait) in new[]
            {
                ("maxRetries 0", 0, (TimeSpan?)null),
                ("maxRetryWait 0", 2, TimeSpan.Zero),
            }
        )
        {
            counter.Reset();
            var single = Client(key, http, retries, wait);
            await ExpectAsync<RateLimitException>(single.StartSearchAsync(["[rate_limit]"]));
            Check(
                counter.Count == 1,
                $"[rate_limit] with {name} sent {counter.Count} requests, expected 1"
            );
        }
    }

    private static async Task ReplayAsync(AlsoAskedClient client, List<string> created)
    {
        var options = new SearchOptions { IdempotencyKey = client.NewIdempotencyKey() };
        var started = await client.StartSearchAsync(Terms, options);
        created.Add(started.Id);
        var replayed = await client.PerformSearchAsync(Terms, options);
        Check(replayed.Id == started.Id, "the replay returns the same search");
        Check(replayed.Meta?.Replayed == true, "the replay is marked replayed");
    }

    private static async Task InsufficientCreditsAsync(
        AlsoAskedClient client,
        CountingHandler counter
    )
    {
        counter.Reset();
        var many = Enumerable
            .Range(0, 251)
            .Select(index => $"smoke term {index.ToString(CultureInfo.InvariantCulture)}")
            .ToList();
        await ExpectAsync<InsufficientCreditsException>(
            client.StartSearchAsync(many, new SearchOptions { Depth = 3 })
        );
        Check(counter.Count == 1, $"the 402 case sent {counter.Count} requests, expected 1");
    }

    private static async Task DeleteAsync(string key, HttpClient http, List<string> created)
    {
        var client = Client(key, http);
        foreach (var id in created.Distinct(StringComparer.Ordinal))
        {
            try
            {
                await client.DeleteSearchAsync(id);
            }
            catch (AlsoAskedException error)
            {
                Log($"couldn't delete {id}: {error.GetType().Name}");
            }
        }
    }
}
