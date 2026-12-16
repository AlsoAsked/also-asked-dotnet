using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Conformance;
using AlsoAsked.Tests.Support;
using Xunit;
using static AlsoAsked.Tests.Support.ScriptedClient;

namespace AlsoAsked.Tests;

/// <summary>Retry, deadline and error-building paths the scenarios leave out, on virtual time.</summary>
public sealed class RetryAndErrorTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";
    private const string Key = "5f7c1d62-3a58-4e31-9c0b-1f6a2d8e4b70";

    private static string Path => "/search/" + SearchId;

    [Fact]
    public async Task ABodyRayIdFillsInForAMissingHeaderOnTheFirstAndOnALaterAttempt()
    {
        var body =
            """{"status":"internal_server","message":"oops","ray_id":"8f00000000000009-LHR"}""";
        using (
            var first = Create(List(Exchange("GET", Path, 500, body)), options =>
                options.MaxRetries = 0
            )
        )
        {
            var error = await Assert.ThrowsAsync<ServerException>(() =>
                first.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
            );
            Assert.Equal("8f00000000000009-LHR", error.RayId);
            Assert.Equal(["8f00000000000009-LHR"], error.RayIds);
            Assert.Contains("8f00000000000009-LHR", error.Message, StringComparison.Ordinal);
        }

        using var later = Create(
            List(
                Exchange("GET", Path, 500, body, headers: ",[\"CF-Ray\",\"8f00000000000001-LHR\"]"),
                Exchange("GET", Path, 500, body)
            ),
            options => options.MaxRetries = 1
        );
        var second = await Assert.ThrowsAsync<ServerException>(() =>
            later.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );
        Assert.Equal(2, second.Attempts);
        Assert.Equal("8f00000000000009-LHR", second.RayId);
        Assert.Equal(["8f00000000000001-LHR", "8f00000000000009-LHR"], second.RayIds);
    }

    [Fact]
    public async Task BodyRayIdsAreRecordedForEveryAttemptAndRedirect()
    {
        using (
            var attempts = Create(
                List(
                    Exchange(
                        "GET",
                        Path,
                        502,
                        """{"status":502,"error_code":502,"ray_id":"body-a"}"""
                    ),
                    Exchange(
                        "GET",
                        Path,
                        502,
                        """{"status":502,"error_code":502,"ray_id":"body-b"}"""
                    )
                ),
                options => options.MaxRetries = 1
            )
        )
        {
            var error = await Assert.ThrowsAsync<ApiException>(() =>
                attempts.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
            );
            Assert.Equal("body-b", error.RayId);
            Assert.Equal(["body-a", "body-b"], error.RayIds);
            Assert.Contains(
                "No request ID; Ray ID body-b",
                error.Message,
                StringComparison.Ordinal
            );
        }

        using var redirect = Create(
            List(
                Exchange(
                    "GET",
                    Path,
                    302,
                    """{"status":302,"ray_id":"redirect-ray"}""",
                    headers: ",[\"Location\",\"https://elsewhere.example/v1.1/search/x\"]"
                )
            ),
            options => options.MaxRetries = 0
        );
        var redirectError = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            redirect.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );
        Assert.Equal("redirect-ray", redirectError.RayId);
        Assert.Equal(["redirect-ray"], redirectError.RayIds);
        Assert.Contains(
            "No request ID; Ray ID redirect-ray",
            redirectError.Message,
            StringComparison.Ordinal
        );

        foreach (
            var ray in new[]
            {
                "\"\"",
                "\"a,b\"",
                "false",
                "1.5",
                "1",
                "1.0",
                "1e3",
                "12345",
                "12345678901234567890",
            }
        )
        {
            using var invalid = Create(
                List(
                    Exchange(
                        "GET",
                        Path,
                        502,
                        $$"""{"status":502,"error_code":502,"ray_id":{{ray}}}"""
                    )
                ),
                options => options.MaxRetries = 0
            );
            var invalidError = await Assert.ThrowsAsync<ApiException>(() =>
                invalid.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
            );
            Assert.Null(invalidError.RayId);
            Assert.Empty(invalidError.RayIds);
        }
    }

    [Fact]
    public async Task ABackoffCutByTheWaitTimeoutAfterANonAmbiguousServerErrorIsATimeout()
    {
        var failure = """{"status":"internal_server","message":"oops"}""";
        using var scripted = Create(List(Exchange("POST", "/search", 500, failure)));

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TimeSpan.FromMilliseconds(100),
                TestContext.Current.CancellationToken
            )
        );

        Assert.True(error.Retryable);
        Assert.Equal(1, error.Attempts);
        Assert.Equal(Key, error.IdempotencyKey);
        Assert.Contains("time limit passed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWaitTimeoutOfZeroEndsTheCallBeforeAnyRequest()
    {
        using var scripted = Create("[]");

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                waitTimeout: TimeSpan.Zero,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(0, error.Attempts);
        Assert.Empty(scripted.Transport.Log);
        Assert.Contains(
            "No request was sent, POST /search.",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("last attempt sent", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConflictWaitCutByTheWaitTimeoutIsOutcomeUnknownWithTheKey()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(List(Exchange("POST", "/search", 409, conflict)));

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TimeSpan.FromMilliseconds(100),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Key, error.IdempotencyKey);
    }

    [Fact]
    public async Task ADecodedListCantBeCastAndChanged()
    {
        using var scripted = Create(List(Exchange("GET", Path, 200, TestClients.SearchJson)));

        var search = await scripted.Client.GetSearchAsync(
            SearchId,
            TestContext.Current.CancellationToken
        );

        Assert.False(search.Queries is System.Collections.Generic.List<Query>);
        Assert.Throws<NotSupportedException>(() =>
            ((System.Collections.Generic.IList<Query>)search.Queries).Add(search.Queries[0])
        );
        Assert.Same(search.Queries, search.WithMeta(null).Queries);
    }

    [Fact]
    public async Task AZeroWaitSendsOnePollAndThenTimesOut()
    {
        using var running = Create(List(Exchange("GET", Path, 200, TestClients.RunningSearchJson)));

        var error = await Assert.ThrowsAsync<SearchWaitTimeoutException>(() =>
            running.Client.WaitForSearchAsync(
                SearchId,
                TimeSpan.Zero,
                TestContext.Current.CancellationToken
            )
        );
        Assert.NotNull(error.LastSearch);

        using var complete = Create(List(Exchange("GET", Path, 200, TestClients.SearchJson)));
        var search = await complete.Client.WaitForSearchAsync(
            SearchId,
            TimeSpan.Zero,
            TestContext.Current.CancellationToken
        );
        Assert.True(search.IsComplete);
    }

    [Fact]
    public async Task APollsBackoffAfterA429RestartsAfterAnyOtherResponse()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(
                Exchange("GET", Path, 429, limited),
                Exchange("GET", Path, 429, limited),
                Exchange("GET", Path, 500),
                Exchange("GET", Path, 429, limited),
                Exchange("GET", Path, 200, TestClients.SearchJson)
            ),
            null,
            0
        );

        var search = await scripted.Client.WaitForSearchAsync(
            SearchId,
            cancellationToken: TestContext.Current.CancellationToken
        );

        // Zero draws give half the backoff: 0.5 s and 1 s for the first two 429s, 0.5 s for the 500's first retry, and
        // 0.5 s again for the 429 that follows it, whose run of 429s began anew.
        Assert.True(search.IsComplete);
        Assert.Equal(2500, scripted.Clock.Mono, 3);
    }

    [Fact]
    public async Task AnAttemptThatEndsTheCallDrawsNoJitter()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(
                Exchange("GET", "/account", 429, limited, headers: ",[\"Retry-After\",\"1\"]"),
                Exchange("GET", "/account", 429, limited, headers: ",[\"Retry-After\",\"1\"]"),
                Exchange("GET", "/account", 500)
            ),
            options => options.MaxRetries = 1,
            0,
            0,
            0.5
        );

        await Assert.ThrowsAsync<RateLimitException>(() =>
            scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken)
        );
        var before = scripted.Clock.Mono;
        await Assert.ThrowsAnyAsync<ApiException>(() =>
            scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        // The second 429 ended the first call without a draw, so the second call's backoff takes the 0 draw: 0.5 s.
        Assert.Equal(500, scripted.Clock.Mono - before, 3);
    }

    [Fact]
    public async Task AResponseAfterItsBoundEndedDrawsNoJitter()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 409, conflict, delayHeaders: 16),
                Exchange(
                    "GET",
                    "/account",
                    500,
                    """{"status":"internal_server","message":"oops"}"""
                ),
                Exchange("GET", "/account", 200, """{"id":"acc_1"}""")
            ),
            options => options.MaxRetries = 1,
            0,
            0.5
        );

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );
        await scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken);

        Assert.Contains(
            "another request is still using the idempotency key",
            error.Message,
            StringComparison.Ordinal
        );
        // The late 409 ended the call without a draw, so the next call's backoff takes the first draw (0): 0.5 s.
        Assert.Equal([500d], scripted.Clock.Sleeps);
        Assert.Equal(16_500, scripted.Clock.Mono, 3);
    }

    [Fact]
    public async Task ACancellationWhenTheResponseArrivesDrawsNoJitter()
    {
        using var source = new CancellationTokenSource();
        var draws = 0;
        var sleeps = 0;
        var seams = new Seams
        {
            Random = () =>
            {
                draws++;
                return 0;
            },
            Sleep = (_, _) =>
            {
                sleeps++;
                return Task.CompletedTask;
            },
            Transport = new ResponseCancellingTransport(source),
        };
        var options = new AlsoAskedClientOptions
        {
            BaseUrl = new Uri("http://127.0.0.1" + BasePath),
            Environment = ApiEnvironment.Sandbox,
            MaxRetries = 1,
        };
        using var client = new AlsoAskedClient(ApiKey, options, seams);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetSearchAsync(SearchId, source.Token)
        );

        Assert.Equal(0, draws);
        Assert.Equal(0, sleeps);
    }

    [Fact]
    public async Task ALateConflictSleepPastTheStartSearchBudgetEndsTheCallWithoutAnotherPost()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(
            List(Exchange("POST", "/search", 409, conflict, headers: ",[\"Retry-After\",\"14\"]")),
            null,
            0.999
        );
        scripted.Clock.SleepOverrun = 5;

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(1, error.Attempts);
        Assert.Equal(Key, error.IdempotencyKey);
        Assert.Equal(TimeSpan.FromSeconds(14), error.RetryAfter);
        Assert.Single(scripted.Transport.Log);
        Assert.Contains(
            "another request is still using the idempotency key",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("6 minutes", error.Message, StringComparison.Ordinal);
        Assert.Equal(15_004, scripted.Clock.Mono, 3);
    }

    [Fact]
    public async Task ALateConflictSleepPastTheWaitTimeoutKeepsTheConflictMessage()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(
            List(Exchange("POST", "/search", 409, conflict, headers: ",[\"Retry-After\",\"14\"]")),
            null,
            0
        );
        scripted.Clock.SleepOverrun = 5;

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TimeSpan.FromMilliseconds(14_002),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(1, error.Attempts);
        Assert.Equal(Key, error.IdempotencyKey);
        Assert.Equal(TimeSpan.FromSeconds(14), error.RetryAfter);
        Assert.Single(scripted.Transport.Log);
        Assert.Contains(
            "another request is still using the idempotency key",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("6 minutes", error.Message, StringComparison.Ordinal);
        Assert.Equal(14_005, scripted.Clock.Mono, 3);
    }

    [Fact]
    public async Task AConflictFollowedByALostResponseKeepsTheConflictMessage()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 409, conflict, headers: ",[\"Retry-After\",\"1\"]"),
                Exchange("POST", "/search", 200, fault: "reset-after-write")
            ),
            options => options.MaxRetries = 0,
            0
        );

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(2, error.Attempts);
        Assert.Equal(Key, error.IdempotencyKey);
        Assert.Contains(
            "another request is still using the idempotency key",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("6 minutes", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConflictFollowedByAnotherResponseUsesTheGenericOutcomeMessage()
    {
        var conflict = """{"status":"idempotency_key_in_progress","message":"in progress"}""";
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 409, conflict, headers: ",[\"Retry-After\",\"1\"]"),
                Exchange("POST", "/search", 500, """{"message":"oops"}""")
            ),
            options => options.MaxRetries = 0,
            0
        );

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(2, error.Attempts);
        Assert.Contains("To get it without paying twice", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "another request is still using the idempotency key",
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStatusOf600IsNotAServerErrorAndIsNotRetried()
    {
        using var get = Create(
            List(Exchange("GET", "/account", 600, """{"message":"weird"}""")),
            options => options.MaxRetries = 2
        );

        var getError = await Assert.ThrowsAsync<ApiException>(() =>
            get.Client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.False(getError.Retryable);
        Assert.Equal(1, getError.Attempts);
        Assert.Single(get.Transport.Log);
        Assert.Empty(get.Clock.Sleeps);

        using var post = Create(
            List(Exchange("POST", "/search", 600, """{"message":"weird"}""")),
            options => options.MaxRetries = 2
        );
        var postError = await Assert.ThrowsAsync<ApiException>(() =>
            post.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );

        Assert.False(postError.Retryable);
        Assert.Equal(1, postError.Attempts);
        Assert.Single(post.Transport.Log);
        Assert.Empty(post.Clock.Sleeps);
    }

    [Fact]
    public async Task AStatusOf599IsStillRetriedAsAServerError()
    {
        using var scripted = Create(
            List(
                Exchange("GET", "/account", 599, """{"message":"weird"}"""),
                Exchange("GET", "/account", 599, """{"message":"weird"}""")
            ),
            options => options.MaxRetries = 1
        );

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken)
        );

        Assert.True(error.Retryable);
        Assert.Equal(2, error.Attempts);
        Assert.Equal([500d], scripted.Clock.Sleeps);
    }

    [Fact]
    public async Task ASleepReturningLateAfterA429StillEndsInThe429sRateLimitError()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(Exchange("POST", "/search", 429, limited, headers: ",[\"Retry-After\",\"10\"]")),
            null,
            0.5
        );
        scripted.Clock.SleepOverrun = 5;

        var error = await Assert.ThrowsAsync<RateLimitException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                waitTimeout: TimeSpan.FromMilliseconds(10_502),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TimeSpan.FromSeconds(10), error.RetryAfter);
    }

    [Fact]
    public async Task AnArgumentErrorFromAnAsyncMethodIsInTheReturnedTask()
    {
        using var scripted = Create(List());

        var wait = scripted.Client.WaitForSearchAsync(
            "",
            cancellationToken: TestContext.Current.CancellationToken
        );
        var verify = Webhooks.VerifyAsync(
            new MemoryStream(),
            (System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<
                string,
                string
            >>)
                null!,
            "key",
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Assert.ThrowsAsync<InvalidArgumentException>(() => wait);
        await Assert.ThrowsAsync<InvalidArgumentException>(() => verify);
    }

    [Theory]
    [InlineData("2026-12-01T12:00:00Z", "2026-12-01T12:00:00.0000000", true)]
    [InlineData("2026-12-01t12:00:00z", "2026-12-01T12:00:00.0000000", true)]
    [InlineData("2026-12-01T12:00:00+00:00", "2026-12-01T12:00:00.0000000", true)]
    [InlineData("2026-12-01T12:00:00+05:30", "2026-12-01T06:30:00.0000000", true)]
    [InlineData("2026-12-01T12:00:00\\u002B05:30", "2026-12-01T06:30:00.0000000", true)]
    [InlineData("2026-12-01T12:00:00-08:00", "2026-12-01T20:00:00.0000000", true)]
    [InlineData("2026-12-01T23:00:00-23:59", "2026-12-02T22:59:00.0000000", true)]
    [InlineData("2026-12-01T12:00:00.123456789Z", "2026-12-01T12:00:00.1234567", true)]
    [InlineData("2026-12-01T12:00:00.5Z", "2026-12-01T12:00:00.5000000", true)]
    [InlineData("0001-01-01T00:30:00+01:00", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:00", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:00+00", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:00+0530", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01 12:00:00Z", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-02-29T12:00:00Z", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T24:00:00Z", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:60Z", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:00+24:00", "1970-01-01T00:00:00.0000000", false)]
    [InlineData("2026-12-01T12:00:00.Z", "1970-01-01T00:00:00.0000000", false)]
    public async Task ATimestampDecodesOnlyFromRfc3339WithAnOffsetAndIsUtc(
        string text,
        string utc,
        bool decodes
    )
    {
        var json =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"running\",\"deleted\":false,"
            + "\"created_at\":\""
            + text
            + "\",\"updated_at\":\"2026-12-01T12:00:00Z\",\"cached_at\":\""
            + text
            + "\"}";
        using var scripted = Create(List(Exchange("GET", Path, 200, json)));

        var search = await scripted.Client.GetSearchAsync(
            SearchId,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(TimeSpan.Zero, search.CreatedAt.Offset);
        Assert.Equal(
            utc,
            search.CreatedAt.UtcDateTime.ToString(
                "yyyy-MM-dd'T'HH:mm:ss.fffffff",
                System.Globalization.CultureInfo.InvariantCulture
            )
        );
        var expectedCachedAt = decodes
            ? System.DateTimeOffset.ParseExact(
                utc,
                "yyyy-MM-dd'T'HH:mm:ss.fffffff",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal
                    | System.Globalization.DateTimeStyles.AdjustToUniversal
            )
            : (System.DateTimeOffset?)null;
        Assert.Equal(expectedCachedAt, search.CachedAt);
        if (decodes)
        {
            Assert.Equal(TimeSpan.Zero, search.CachedAt!.Value.Offset);
        }
    }

    [Theory]
    [InlineData("1796126400")]
    [InlineData("null")]
    [InlineData("{\"at\":\"2026-12-01T12:00:00Z\"}")]
    [InlineData("[\"2026-12-01T12:00:00Z\"]")]
    public async Task ATimestampThatIsNotAStringDecodesAsMissing(string value)
    {
        var json =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"running\",\"deleted\":false,\"created_at\":"
            + value
            + ",\"updated_at\":\"2026-12-01T12:00:00Z\",\"cached_at\":"
            + value
            + "}";
        using var scripted = Create(List(Exchange("GET", Path, 200, json)));

        var search = await scripted.Client.GetSearchAsync(
            SearchId,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(0), search.CreatedAt);
        Assert.Null(search.CachedAt);
        Assert.Equal(2026, search.UpdatedAt.Year);
    }

    [Fact]
    public void WritingATimestampThroughTheConverterIsNotSupported()
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);

        Assert.Throws<NotSupportedException>(() =>
            new UtcTimestampConverter().Write(
                writer,
                DateTimeOffset.FromUnixTimeSeconds(0),
                new JsonSerializerOptions()
            )
        );
    }

    [Fact]
    public void TimestampsOutsideTheSupportedUtcYearsDecodeAsMissing()
    {
        Assert.Null(UtcTimestampConverter.Parse("0001-01-01T00:00:00+01:00"));
        Assert.Null(UtcTimestampConverter.Parse("9999-12-31T23:59:59-01:00"));
        Assert.Equal(
            new DateTimeOffset(1, 1, 1, 0, 0, 0, TimeSpan.Zero),
            UtcTimestampConverter.Parse("0001-01-01T00:00:00Z")
        );
        Assert.Equal(
            new DateTimeOffset(9999, 12, 31, 23, 59, 59, TimeSpan.Zero),
            UtcTimestampConverter.Parse("9999-12-31T23:59:59Z")
        );
    }

    [Theory]
    [InlineData("queueing")]
    [InlineData("pending")]
    [InlineData("running")]
    [InlineData("fetching")]
    public async Task ARunningSearchIsNotCompleteEvenWhenTheServerSentQueries(string status)
    {
        var json =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\""
            + status
            + "\",\"deleted\":false,\"queries\":[{\"term\":\"broad beans\",\"status\":\"success\",\"results\":[{\"question\":\"A?\",\"position\":[1]}]}],"
            + "\"created_at\":\"2026-12-01T12:00:00+00:00\",\"updated_at\":\"2026-12-01T12:00:00+00:00\"}";
        using var scripted = Create(List(Exchange("GET", Path, 200, json)));

        var search = await scripted.Client.GetSearchAsync(
            SearchId,
            TestContext.Current.CancellationToken
        );

        Assert.False(search.IsComplete);
        var query = Assert.Single(search.Queries);
        Assert.Equal("broad beans", query.Term);
        Assert.Single(query.Results);
    }

    [Fact]
    public async Task ATimeoutAfterAnAnsweredAttemptCarriesTheLastResponsesDetails()
    {
        using var scripted = Create(
            List(
                Exchange(
                    "GET",
                    Path,
                    429,
                    headers: ",[\"X-Request-Id\",\"req-1\"],[\"CF-Ray\",\"8f0000000000000a-LHR\"],[\"X-AlsoAsked-Credits\",\"41\"],[\"Retry-After\",\"1\"]"
                ),
                Exchange("GET", Path, 200, fault: "timeout"),
                Exchange("GET", Path, 200, fault: "timeout")
            ),
            options => options.MaxRetries = 2
        );

        var error = await Assert.ThrowsAsync<ApiTimeoutException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Equal("req-1", error.RequestId);
        Assert.Equal("8f0000000000000a-LHR", error.RayId);
        Assert.Equal(41, error.Credits);
        Assert.Equal(TimeSpan.FromSeconds(1), error.RetryAfter);
    }

    [Fact]
    public async Task AnErrorResponseWithoutARequestIdTakesTheLastOneTheCallSaw()
    {
        using var scripted = Create(
            List(
                Exchange("GET", Path, 500, headers: ",[\"X-Request-Id\",\"req-1\"]"),
                Exchange("GET", Path, 500)
            ),
            options => options.MaxRetries = 1
        );

        var error = await Assert.ThrowsAsync<ApiException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Equal("req-1", error.RequestId);
    }

    [Fact]
    public async Task ARateLimitWaitCutByTheWaitTimeoutIsTheRateLimitError()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(Exchange("POST", "/search", 429, limited, headers: ",[\"Retry-After\",\"30\"]"))
        );

        var error = await Assert.ThrowsAsync<RateLimitException>(() =>
            scripted.Client.PerformSearchAsync(
                ["broad beans"],
                waitTimeout: TimeSpan.FromSeconds(1),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(TimeSpan.FromSeconds(30), error.RetryAfter);
    }

    [Fact]
    public async Task ARetriedConnectionFailureCutByTheWaitTimeoutKeepsWhatTheCallKnew()
    {
        using var post = Create(List(Exchange("POST", "/search", 200, fault: "reset-after-write")));
        var postError = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            post.Client.PerformSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                waitTimeout: TimeSpan.FromMilliseconds(100),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(Key, postError.IdempotencyKey);
        Assert.Equal(1, postError.Attempts);
        Assert.Equal(["broad beans"], postError.SearchInputs.Terms);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            postError.FirstSentAt
        );
        Assert.Equal(postError.FirstSentAt.AddHours(24), postError.RetryBefore);
        Assert.Contains(
            "No usable response from POST /search after 1 attempt",
            postError.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "No response; last attempt sent at 2026-12-01T12:00:00Z, POST /search.",
            postError.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            $"PerformSearchAsync(terms, new SearchOptions {{ IdempotencyKey = \"{Key}\" }})",
            postError.Message,
            StringComparison.Ordinal
        );

        using var wait = Create(List(Exchange("GET", Path, 200, fault: "reset-before-write")));
        var waitError = await Assert.ThrowsAsync<SearchWaitTimeoutException>(() =>
            wait.Client.WaitForSearchAsync(
                SearchId,
                TimeSpan.FromMilliseconds(100),
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(SearchId, waitError.SearchId);
        Assert.Null(waitError.LastSearch);
        Assert.Null(waitError.IdempotencyKey);
        Assert.Null(waitError.RequestId);
        Assert.Null(waitError.RayId);
        Assert.Null(waitError.RetryAfter);
        Assert.Contains(
            $"Search {SearchId} is still running.",
            waitError.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            $"No response; last attempt sent at 2026-12-01T12:00:00Z, GET /search/{SearchId}.",
            waitError.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AWaitTimeoutThatPassesBeforeTheNextPollEndsTheWaitWithTheLastSearch()
    {
        using var scripted = Create(
            List(Exchange("GET", Path, 200, TestClients.RunningSearchJson))
        );

        var error = await Assert.ThrowsAsync<SearchWaitTimeoutException>(() =>
            scripted.Client.WaitForSearchAsync(
                SearchId,
                TimeSpan.FromSeconds(3),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(SearchId, error.SearchId);
        Assert.NotNull(error.LastSearch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInjectedClientThatFollowedARedirectIsAnUnexpectedResponseAfterOneRequest(
        bool bodyFails
    )
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = bodyFails
                    ? new FailingContent()
                    : new StringContent("<html>landing</html>", Encoding.UTF8, "text/html"),
                RequestMessage = new HttpRequestMessage(
                    HttpMethod.Get,
                    "https://elsewhere.example/landing"
                ),
            };
            return response;
        });
        using var client = TestClients.Create(handler, maxRetries: 2);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Single(handler.Requests);
        Assert.Contains("elsewhere.example", error.Location, StringComparison.Ordinal);
        Assert.StartsWith(
            "An injected HttpClient followed a redirect from api.example.test to elsewhere.example; its API key was sent to the other host. Set AllowAutoRedirect = false on its handler.",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(TestClients.ApiKey, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AResponseWithNoContentIsAnEmptyBody()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = null,
        });
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Equal(200, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ARedirectWithNoContentKeepsTheNeverFollowedMessage()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found) { Content = null };
            response.Headers.TryAddWithoutValidation(
                "Location",
                "https://elsewhere.example/landing"
            );
            return response;
        });
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Contains("redirects are never followed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARateLimitOfAnIteratorRequestCarriesItsPageAndItsStackTrace()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(Exchange("GET", "/search", 429, limited, headers: ",[\"Retry-After\",\"30\"]")),
            options => options.MaxRetryWait = TimeSpan.Zero
        );

        var error = await Assert.ThrowsAsync<RateLimitException>(async () =>
        {
            await foreach (
                var item in scripted.Client.IterateSearchesAsync(
                    page: 3,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            )
            {
                Assert.NotNull(item);
            }
        });

        Assert.Equal(3, error.Page);
        Assert.Equal(TimeSpan.FromSeconds(30), error.RetryAfter);
        Assert.Contains("slow down", error.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(error.StackTrace));
    }

    [Fact]
    public void IteratingADisposedClientThrowsBeforeReturningTheEnumerable()
    {
        using var scripted = Create(List());
        scripted.Client.Dispose();

        Assert.Throws<ConfigurationException>(() =>
        {
            scripted.Client.IterateSearchesAsync(
                cancellationToken: TestContext.Current.CancellationToken
            );
        });
        Assert.Empty(scripted.Transport.Log);
    }

    [Fact]
    public async Task ARateLimitOfAPlainListCallHasNoPage()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(Exchange("GET", "/search", 429, limited, headers: ",[\"Retry-After\",\"30\"]")),
            options => options.MaxRetryWait = TimeSpan.Zero
        );

        var error = await Assert.ThrowsAsync<RateLimitException>(() =>
            scripted.Client.ListSearchesAsync(3, 10, TestContext.Current.CancellationToken)
        );

        Assert.Null(error.Page);
    }

    [Fact]
    public async Task ARedirectWithinTheSameHostIsNotTheOtherHostMessage()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(
                HttpMethod.Get,
                "https://api.example.test:8443/v1.1/elsewhere"
            ),
        });
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.StartsWith(
            "The API redirected to https://api.example.test:8443/v1.1/elsewhere; redirects are never followed.",
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheOtherHostMessageIsTheContractsTemplate()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var template = JsonUtil
            .ReadFile(System.IO.Path.Combine(Corpus.ConformanceDir, "contract", "errors.json"))
            .At("templates")
            .At("UnexpectedResponseError.injectedRedirect")
            .At("text")
            .Str()!;
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://elsewhere.example/x"),
        });
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.StartsWith(
            template
                .Replace("{sentHost}", "api.example.test", StringComparison.Ordinal)
                .Replace("{finalHost}", "elsewhere.example", StringComparison.Ordinal),
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task APlainRedirectTheClientReturnedKeepsTheNeverFollowedMessage()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.TryAddWithoutValidation(
                "Location",
                "https://elsewhere.example/landing"
            );
            return response;
        });
        using var client = TestClients.Create(handler);

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.StartsWith(
            "The API redirected to https://elsewhere.example/landing; redirects are never followed.",
            error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("injected", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestClients.ApiKey, error.ToString(), StringComparison.Ordinal);
    }

    private sealed class FailingContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.CompletedTask;

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new ResetStream());

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }

    [Theory]
    [InlineData(503, """{"status":"invalid_body","message":"Bad body."}""")]
    [InlineData(404, """{"status":"insufficient_credits","message":"No credits."}""")]
    public async Task ATypedBodyOnTheWrongStatusAfterALostPostLeavesTheOutcomeUnknown(
        int status,
        string body
    )
    {
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 200, fault: "reset-after-write"),
                Exchange("POST", "/search", status, body)
            ),
            options => options.MaxRetries = 1
        );

        var error = await Assert.ThrowsAsync<SearchOutcomeUnknownException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(Key, error.IdempotencyKey);
    }

    [Fact]
    public async Task ATypedBodyOnItsOwnStatusAfterALostPostProvesNoSearchExists()
    {
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 200, fault: "reset-after-write"),
                Exchange(
                    "POST",
                    "/search",
                    402,
                    """{"status":"insufficient_credits","message":"No credits."}"""
                )
            )
        );

        await Assert.ThrowsAsync<InsufficientCreditsException>(() =>
            scripted.Client.StartSearchAsync(
                ["broad beans"],
                new SearchOptions { IdempotencyKey = Key },
                TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task TheGetThatConfirmsADeleteIsRetriedWithItsOwnBudget()
    {
        using var scripted = Create(
            List(
                Exchange("DELETE", Path, 200, fault: "reset-after-write"),
                Exchange(
                    "DELETE",
                    Path,
                    404,
                    """{"status":"not_found","message":"No such search."}"""
                ),
                Exchange("GET", Path, 500, """{"status":"internal_server","message":"oops"}"""),
                Exchange("GET", Path, 200, """{"deleted":true}""")
            ),
            options => options.MaxRetries = 2
        );

        await scripted.Client.DeleteSearchAsync(SearchId, TestContext.Current.CancellationToken);

        Assert.Equal(4, scripted.Transport.Consumed);
    }

    [Fact]
    public async Task AnUnknownEndpointErrorIsTheBodysMessageAlone()
    {
        const string Message =
            "Check that the URL includes the API version, for example https://alsoaskedapi.com/v1.1/search.";
        using var scripted = Create(
            List(
                Exchange(
                    "GET",
                    Path,
                    404,
                    "{\"status\":\"unknown_endpoint\",\"message\":\"" + Message + "\"}"
                )
            )
        );

        var error = await Assert.ThrowsAsync<UnknownEndpointException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.StartsWith(Message, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("base URL", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABaseUrlThatUriRewritesToV1IsRefused()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                ScriptedClient.ApiKey,
                new AlsoAskedClientOptions { BaseUrl = new Uri("https://h.example/%761") }
            )
        );

        Assert.Contains("v1", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://h.example/v1.1/./gateway", "dot segment")]
    [InlineData("https://h.example/v1.1/../v1.1", "dot segment")]
    [InlineData("https://h.example/v1.1/%2e/gateway", "dot segment")]
    [InlineData("https://h.example/v1.1/%2E%2E/v1.1", "dot segment")]
    [InlineData("https://h.example/v1.1/.%2e/v1.1", "dot segment")]
    [InlineData("https://h.example/v1.1\\v1", "backslash")]
    [InlineData("https://h.example/v1\\1/v1.1", "backslash")]
    [InlineData("https://h.example/v1.1/a b", "whitespace or control")]
    [InlineData("https://h.example/v1.1/v\t1", "whitespace or control")]
    [InlineData("https://h.example/v1.1/v\u00001", "whitespace or control")]
    public void ABaseUrlWithDotSegmentsBackslashesOrInnerSpaceIsRefused(
        string written,
        string expected
    )
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                ScriptedClient.ApiKey,
                new AlsoAskedClientOptions { BaseUrl = new Uri(written) }
            )
        );

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALayeredContentEncodingIsNamedNotTreatedAsGzip()
    {
        using var scripted = Create(
            List(
                Exchange(
                    "GET",
                    Path,
                    200,
                    """{"id":"k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg","status":"success"}""",
                    headers: ",[\"Content-Encoding\",\"gzip, br\"]"
                )
            )
        );

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Contains("gzip, br", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APerformSearchRunningWhenTheClientIsDisposedStillReturnsThePaidForSearch()
    {
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 200, TestClients.RunningSearchJson),
                Exchange("GET", Path, 200, TestClients.SearchJson)
            )
        );
        scripted.Clock.At(2_000, scripted.Client.Dispose);

        var search = await scripted.Client.PerformSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(search.IsComplete);
    }

    [Fact]
    public async Task AWaitForSearchRunningWhenTheClientIsDisposedStillReturnsTheSearch()
    {
        using var scripted = Create(
            List(
                Exchange("GET", Path, 200, TestClients.RunningSearchJson),
                Exchange("GET", Path, 200, TestClients.SearchJson)
            )
        );
        scripted.Clock.At(2_000, scripted.Client.Dispose);

        var search = await scripted.Client.WaitForSearchAsync(
            SearchId,
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(search.IsComplete);
        Assert.Equal(2, scripted.Transport.Log.Count);
    }

    [Fact]
    public async Task ARetryRunningWhenTheClientIsDisposedFinishesTheCall()
    {
        using var scripted = Create(
            List(
                Exchange(
                    "POST",
                    "/search",
                    500,
                    """{"status":"internal_server","message":"oops"}"""
                ),
                Exchange("POST", "/search", 200, TestClients.RunningSearchJson)
            )
        );
        scripted.Clock.At(100, scripted.Client.Dispose);

        var search = await scripted.Client.StartSearchAsync(
            ["broad beans"],
            new SearchOptions { IdempotencyKey = Key },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(SearchId, search.Id);
        Assert.Equal(2, scripted.Transport.Log.Count);
    }

    [Fact]
    public async Task DisposingDuringIterationStopsAtTheNextPage()
    {
        var page = """{"results":[{"id":"first"}],"total":2,"page":1}""";
        using var scripted = Create(List(Exchange("GET", "/search", 200, page)));
        var seen = new System.Collections.Generic.List<string>();

        await Assert.ThrowsAsync<ConfigurationException>(async () =>
        {
            await foreach (
                var item in scripted.Client.IterateSearchesAsync(
                    page: 1,
                    count: 1,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            )
            {
                seen.Add(item.Id);
                scripted.Client.Dispose();
            }
        });

        Assert.Equal(["first"], seen);
        Assert.Single(scripted.Transport.Log);
    }

    [Fact]
    public void NewIdempotencyKeyWorksAfterDispose()
    {
        using var scripted = Create(List());
        scripted.Client.Dispose();

        var key = scripted.Client.NewIdempotencyKey();

        Assert.True(Matcher.IsUuid4(key));
        Assert.Empty(scripted.Transport.Log);
    }

    [Fact]
    public async Task StartSearchSleepsThroughARateLimitLongerThanTheWaitLimit()
    {
        var limited = """{"status":"rate_limit_exceeded","message":"slow down"}""";
        using var scripted = Create(
            List(
                Exchange("POST", "/search", 429, limited, headers: ",[\"Retry-After\",\"1500\"]"),
                Exchange("POST", "/search", 200, TestClients.RunningSearchJson)
            ),
            options => options.MaxRetryWait = TimeSpan.FromHours(1)
        );

        var search = await scripted.Client.StartSearchAsync(
            ["broad beans"],
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.False(search.IsComplete);
        Assert.True(scripted.Clock.Mono >= 1_500_000);
    }

    [Fact]
    public async Task ATwoHundredWithAnEncodingTheSdkCantReadIsAnUnexpectedResponseNamingIt()
    {
        using var scripted = Create(
            List(
                Exchange(
                    "GET",
                    Path,
                    200,
                    """{"id":"k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg","status":"success"}""",
                    headers: ",[\"Content-Encoding\",\"br\"]"
                )
            )
        );

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Contains("br", error.Message, StringComparison.Ordinal);
        Assert.False(error.Retryable);
        Assert.Equal(1, error.Attempts);
    }

    private sealed class ResetStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new IOException("The other host reset the connection.");

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class ResponseCancellingTransport : IAttemptTransport
    {
        private readonly CancellationTokenSource source;

        internal ResponseCancellingTransport(CancellationTokenSource source) =>
            this.source = source;

        public Task<TransportResponse> SendAsync(
            TransportRequest request,
            double timeToHeaders,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new TransportResponse(
                    500,
                    [new("Content-Type", "application/json")],
                    new CancellingStream(
                        Encoding.UTF8.GetBytes("""{"status":"internal_server","message":"oops"}"""),
                        source
                    ),
                    null,
                    null
                )
            );
    }

    private sealed class CancellingStream : MemoryStream
    {
        private readonly CancellationTokenSource source;

        internal CancellingStream(byte[] body, CancellationTokenSource source)
            : base(body) => this.source = source;

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        )
        {
            var read = base.Read(buffer, offset, count);
            if (read == 0)
            {
                source.Cancel();
            }

            return Task.FromResult(read);
        }
    }
}
