using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Requests;
using AlsoAsked.Tests.Conformance;
using Xunit;

#pragma warning disable CA5394 // Seeded property-style tests: determinism, not security.

namespace AlsoAsked.Tests;

/// <summary>Deterministic property-style checks for the decoders and the retry policy (seeded Random).</summary>
public sealed class PropertyTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void RandomWrongTypedBodiesDecodeToDefaultsAndOnlyIdCanFail()
    {
        var random = new Random(20261215);
        string[] idValues = ["\"" + SearchId + "\"", "null", "12345", "true", "[]", "{}", "false"];
        for (var iteration = 0; iteration < 300; iteration++)
        {
            var id = idValues[random.Next(idValues.Length)];
            var fields = new StringBuilder();
            foreach (
                var name in new[]
                {
                    "language",
                    "region",
                    "status",
                    "depth",
                    "cached",
                    "latitude",
                    "longitude",
                    "queries",
                }
            )
            {
                if (fields.Length > 0)
                {
                    fields.Append(',');
                }

                fields.Append('"').Append(name).Append("\":");
                fields.Append(RandomValue(random));
            }

            var body = "{\"id\":" + id + "," + fields + "}";
            if (id != "\"" + SearchId + "\"")
            {
                Assert.Throws<DecodeException>(() => WireReader.DecodeSearch(Utf8(body), null));
                continue;
            }

            var search = WireReader.DecodeSearch(Utf8(body), null);
            Assert.Equal(SearchId, search.Id);
            Assert.NotNull(search.Queries);
            Assert.Equal(TimeSpan.Zero, search.CreatedAt.Offset);
            Assert.Equal(TimeSpan.Zero, search.UpdatedAt.Offset);
            Assert.All(search.Queries, query => Assert.NotNull(query.Results));
            foreach (var query in search.Queries)
            {
                Assert.All(query.Results, result => Assert.NotNull(result.Position));
            }

            if (search.Coordinates is { } coordinates)
            {
                Assert.False(
                    double.IsNaN(coordinates.Latitude) || double.IsInfinity(coordinates.Latitude)
                );
                Assert.False(
                    double.IsNaN(coordinates.Longitude) || double.IsInfinity(coordinates.Longitude)
                );
            }
        }
    }

    [Fact]
    public void BackoffStaysWithinItsJitteredCapAndRisesWithTheDraw()
    {
        var random = new Random(98765);
        for (var retry = 1; retry <= 40; retry++)
        {
            var cap = Math.Min(Defaults.BackoffCap, Defaults.BackoffBase * Math.Pow(2, retry - 1));
            var low = Policy.Backoff(retry, 0);
            var high = Policy.Backoff(retry, 1);
            Assert.Equal(cap / 2, low, 6);
            Assert.Equal(cap, high, 6);
            for (var draw = 0; draw < 20; draw++)
            {
                var first = Policy.Backoff(retry, random.NextDouble());
                var second = Policy.Backoff(retry, random.NextDouble());
                Assert.InRange(first, cap / 2, cap);
                Assert.InRange(second, cap / 2, cap);
                Assert.True(first >= low && second <= high);
            }
        }
    }

    [Fact]
    public void BoundedDelayNeverExceedsItsDelayOrAnyActiveBound()
    {
        var random = new Random(13579);
        for (var iteration = 0; iteration < 500; iteration++)
        {
            var delay = random.NextDouble() * 20_000;
            var clock = new VirtualClock(0, 0);
            var bounds = new List<Bound?>();
            for (var index = 0; index < random.Next(0, 4); index++)
            {
                var limit = random.NextDouble() * 10_000;
                bounds.Add(new Bound(limit, clock));
            }

            clock.Advance(random.NextDouble() * 2_000, TestContext.Current.CancellationToken);
            var expectedRemaining = bounds
                .Where(bound => bound is not null)
                .Select(bound => bound!.Remaining())
                .DefaultIfEmpty(double.PositiveInfinity)
                .Min();
            var (sleep, cut) = Policy.BoundedDelay(delay, bounds);

            Assert.True(sleep >= 0);
            Assert.True(sleep <= delay);
            if (cut)
            {
                Assert.True(delay >= expectedRemaining - 1e-9);
                Assert.Equal(expectedRemaining, sleep, 9);
            }
            else
            {
                Assert.Equal(delay, sleep);
                Assert.True(delay < expectedRemaining);
            }
        }
    }

    [Fact]
    public void ClassificationFollowsTheRetryPolicyInvariants()
    {
        var random = new Random(24680);
        string?[] typedStatuses =
        [
            null,
            "internal_server",
            "idempotency_key_in_progress",
            "validation",
            "rate_limit_exceeded",
        ];
        for (var iteration = 0; iteration < 2000; iteration++)
        {
            var status = random.Next(100, 700);
            var typed = typedStatuses[random.Next(typedStatuses.Length)];
            var isPost = random.Next(2) == 0;
            var poll = random.Next(2) == 0;
            double? retryAfter = random.Next(3) switch
            {
                0 => null,
                1 => random.Next(0, 61) * 1000,
                _ => random.Next(0, 61) * 1000 + 250,
            };
            var retryNumber = random.Next(1, 6);
            var rateLimitRun = random.Next(1, 6);
            var conflictAttempt = random.Next(1, 6);
            var action = Policy.Classify(
                new Classification(
                    status,
                    typed,
                    isPost,
                    poll,
                    retryAfter,
                    retryNumber,
                    rateLimitRun,
                    conflictAttempt,
                    Defaults.MaxRetryWait
                )
            );

            if (status is >= 200 and < 300)
            {
                Assert.Equal(ActionKind.Done, action.Kind);
            }
            else if (status is >= 300 and < 400)
            {
                Assert.Equal(ActionKind.Raise, action.Kind);
            }
            else if (status == 409 && isPost && typed == "idempotency_key_in_progress")
            {
                Assert.Equal(ActionKind.Retry, action.Kind);
                Assert.True(action.Conflict);
                Assert.True(action.Ambiguous);
                var delay = action.DelayFor!(random.NextDouble());
                Assert.InRange(delay, Defaults.ConflictMinimumWait, 31_000);
            }
            else if (status == 429)
            {
                if (!poll && retryAfter is { } wait && wait > Defaults.MaxRetryWait)
                {
                    Assert.Equal(ActionKind.Raise, action.Kind);
                }
                else
                {
                    Assert.Equal(ActionKind.Retry, action.Kind);
                    Assert.True(action.RateLimited);
                    var delay = action.DelayFor!(random.NextDouble());
                    Assert.True(delay >= 0);
                    if (retryAfter is { } known)
                    {
                        Assert.InRange(delay, known, known + Defaults.RetryAfterJitter);
                    }
                    else
                    {
                        var count = poll ? rateLimitRun : retryNumber;
                        var cap = Math.Min(
                            Defaults.BackoffCap,
                            Defaults.BackoffBase * Math.Pow(2, count - 1)
                        );
                        Assert.InRange(delay, cap / 2, cap);
                    }
                }
            }
            else if (Policy.IsRetryableServerStatus(status))
            {
                Assert.Equal(ActionKind.Retry, action.Kind);
                Assert.Equal(isPost && typed != "internal_server", action.Ambiguous);
                var delay = action.DelayFor!(random.NextDouble());
                var cap = Math.Min(
                    Defaults.BackoffCap,
                    Defaults.BackoffBase * Math.Pow(2, retryNumber - 1)
                );
                Assert.InRange(delay, cap / 2, cap);
            }
            else
            {
                Assert.Equal(ActionKind.Raise, action.Kind);
            }
        }
    }

    private static string RandomValue(Random random) =>
        random.Next(9) switch
        {
            0 => "null",
            1 => "true",
            2 => "false",
            3 => "\"text\"",
            4 => random.Next(-1000, 1000).ToString(CultureInfo.InvariantCulture),
            5 => random.NextDouble().ToString("R", CultureInfo.InvariantCulture),
            6 => "[]",
            7 => "{}",
            _ => "\"success\"",
        };
}
#pragma warning restore CA5394
