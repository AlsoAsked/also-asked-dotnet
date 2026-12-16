using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Requests;
using Xunit;

#pragma warning disable CA5394 // Seeded property-style tests: determinism, not security.

namespace AlsoAsked.Tests;

/// <summary>Deterministic property-style checks for the decoders and the retry policy (seeded Random).</summary>
public sealed class PropertyTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Theory]
    [InlineData("0", 0)]
    [InlineData("-0", 0)]
    [InlineData("-0.0", 0)]
    [InlineData("52", 52)]
    [InlineData("52.0", 52)]
    [InlineData("1.1e2", 110)]
    [InlineData("-1.1e2", -110)]
    [InlineData("1.10e1", 11)]
    [InlineData("100e-2", 1)]
    [InlineData("1e18", 1_000_000_000_000_000_000L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("-9223372036854775808", long.MinValue)]
    public void IntegerParserAcceptsIntegralNumbersInRange(string token, long expected)
    {
        Assert.True(WireReader.TryInteger(token, long.MinValue, long.MaxValue, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("x")]
    [InlineData("+1")]
    [InlineData("1 ")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("1e2x")]
    [InlineData("1.2.3")]
    [InlineData("3.9")]
    [InlineData("0.1")]
    [InlineData("9223372036854775808")]
    [InlineData("99999999999999999999")]
    [InlineData("1e999")]
    [InlineData("1e999999999999")]
    [InlineData("-1e999999999999")]
    [InlineData("1e-999999999999")]
    public void IntegerParserRejectsNonNumbersFractionsAndOverflows(string token)
    {
        Assert.False(WireReader.TryInteger(token, long.MinValue, long.MaxValue, out _));
        Assert.False(WireReader.TryInteger(token, int.MinValue, int.MaxValue, out _));
    }

    [Fact]
    public void IntegerDecodingAcceptsExactlyTheIntegralInRangeNumbers()
    {
        var random = new Random(123456);
        for (var iteration = 0; iteration < 500; iteration++)
        {
            var negative = random.Next(2) == 0 ? "-" : string.Empty;
            var digits = random.Next(1, 100_000).ToString(CultureInfo.InvariantCulture);
            var fraction = random.Next(4) switch
            {
                0 => string.Empty,
                1 => "." + new string('0', random.Next(1, 4)),
                _ => "." + random.Next(1, 999).ToString(CultureInfo.InvariantCulture),
            };
            var exponent = random.Next(-4, 5);
            var token =
                negative
                + digits
                + fraction
                + (
                    exponent == 0
                        ? string.Empty
                        : "e" + exponent.ToString(CultureInfo.InvariantCulture)
                );
            var parsed = decimal.TryParse(
                token,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value
            );
            var expected =
                parsed
                && value == decimal.Truncate(value)
                && value <= int.MaxValue
                && value >= int.MinValue
                    ? (int?)value
                    : null;
            var body = "{\"id\":\"" + SearchId + "\",\"depth\":" + token + "}";
            var search = Mapper.DecodeSearch(Utf8(body), null);
            Assert.Equal(expected, search.Depth);
        }
    }

    [Fact]
    public void IntegerTokensWithExponentsDecodeExactly()
    {
        var random = new Random(654321);
        for (var iteration = 0; iteration < 300; iteration++)
        {
            var value = random.Next(-1_000_000, 1_000_000);
            var text = value.ToString(CultureInfo.InvariantCulture);
            var token = (iteration % 4) switch
            {
                0 => text,
                1 => text + ".0",
                2 => text + "e0",
                _ => value % 10 == 0
                    ? (value / 10).ToString(CultureInfo.InvariantCulture) + "e1"
                    : text,
            };
            var body = "{\"id\":\"" + SearchId + "\",\"depth\":" + token + "}";
            Assert.Equal(value, Mapper.DecodeSearch(Utf8(body), null).Depth);
        }
    }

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
                Assert.Throws<DecodeException>(() => Mapper.DecodeSearch(Utf8(body), null));
                continue;
            }

            var search = Mapper.DecodeSearch(Utf8(body), null);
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
    public void RandomValidTimestampsRoundTripAndTruncateTheirFraction()
    {
        var random = new Random(424242);
        for (var iteration = 0; iteration < 300; iteration++)
        {
            var year = random.Next(1970, 2100);
            var month = random.Next(1, 13);
            var day = random.Next(1, DateTime.DaysInMonth(year, month) + 1);
            var hour = random.Next(0, 24);
            var minute = random.Next(0, 60);
            var second = random.Next(0, 60);
            var fractionDigits = random.Next(0, 10);
            var fraction = string.Concat(
                Enumerable.Range(0, fractionDigits).Select(_ => random.Next(10))
            );
            var offsetMinutes = random.Next(-23 * 60 - 59, 23 * 60 + 60);
            var sign = offsetMinutes < 0 ? "-" : "+";
            var absolute = Math.Abs(offsetMinutes);
            var offset = new TimeSpan(
                Math.Sign(offsetMinutes) * (absolute / 60),
                Math.Sign(offsetMinutes) * (absolute % 60),
                0
            );
            var text =
                $"{year:0000}-{month:00}-{day:00}T{hour:00}:{minute:00}:{second:00}"
                + (fractionDigits == 0 ? string.Empty : "." + fraction)
                + $"{sign}{absolute / 60:00}:{absolute % 60:00}";
            var expectedTicks =
                new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc).Ticks
                + (
                    fractionDigits == 0
                        ? 0
                        : long.Parse(
                            fraction.Length > 7
                                ? fraction.Substring(0, 7)
                                : fraction.PadRight(7, '0'),
                            CultureInfo.InvariantCulture
                        )
                )
                - offset.Ticks;
            var expected = new DateTimeOffset(expectedTicks, TimeSpan.Zero);

            var parsed = UtcTimestampConverter.Parse(text);

            Assert.Equal(expected, parsed);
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
            var now = 0d;
            var bounds = new List<Bound?>();
            for (var index = 0; index < random.Next(0, 4); index++)
            {
                var limit = random.NextDouble() * 10_000;
                bounds.Add(new Bound(limit, () => now));
            }

            now = random.NextDouble() * 2_000;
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
