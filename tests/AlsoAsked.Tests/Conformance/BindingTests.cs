using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Argument and in-process header bindings of the conformance runner.</summary>
public sealed class BindingTests
{
    private sealed class FakeError : Exception
    {
        public FakeError()
            : this(idempotencyKey: null, page: null) { }

        public FakeError(string message)
            : base(message) { }

        public FakeError(string message, Exception innerException)
            : base(message, innerException) { }

        internal FakeError(string? idempotencyKey, int? page)
            : base("fake")
        {
            IdempotencyKey = idempotencyKey;
            Page = page;
        }

        public string? IdempotencyKey { get; }

        public int? Page { get; }
    }

    private sealed class FakeMeta
    {
        public string? IdempotencyKey { get; init; }
    }

    private sealed class FakeValue
    {
        public FakeMeta? Meta { get; init; }
    }

    private static Dictionary<string, object?> Steps() =>
        new(StringComparer.Ordinal)
        {
            ["s1"] = new FakeError("key-from-error", 4),
            ["s2"] = new FakeValue { Meta = new FakeMeta { IdempotencyKey = "key-from-meta" } },
            ["s3"] = new FakeError(idempotencyKey: null, page: null),
        };

    [Fact]
    public void ValidErrorMetaAndValueBindingsResolve()
    {
        var steps = Steps();

        Assert.Equal("key-from-error", StepCaller.Reference("s1.error.idempotencyKey", steps));
        Assert.Equal(4, StepCaller.Reference("s1.error.page", steps));
        Assert.Equal("key-from-meta", StepCaller.Reference("s2.meta.idempotencyKey", steps));
        Assert.Equal("key-from-meta", StepCaller.Reference("s2.value.meta.idempotencyKey", steps));
        Assert.Equal(
            "key-from-error",
            StepCaller.Resolve(JsonNode.Parse("""{"$ref":"s1.error.idempotencyKey"}"""), steps)
        );
    }

    [Theory]
    [InlineData("missing.error.idempotencyKey")]
    [InlineData("s2.error.idempotencyKey")]
    [InlineData("s1.value.idempotencyKey")]
    [InlineData("s1.error.missing")]
    [InlineData("s3.error.idempotencyKey")]
    [InlineData("s1.other.idempotencyKey")]
    [InlineData("s1")]
    public void UnresolvedMissingOrNullBindingsThrow(string reference)
    {
        Assert.Throws<BindingException>(() => StepCaller.Reference(reference, Steps()));
    }

    [Fact]
    public void ResolveFailsOnAMissingBinding()
    {
        Assert.Throws<BindingException>(() =>
            StepCaller.Resolve(JsonNode.Parse("""{"$ref":"s1.error.missing"}"""), Steps())
        );
    }

    [Fact]
    public void ResolveReadsNumbersDurationsAndStrings()
    {
        var steps = Steps();
        Assert.True(
            double.IsNaN(
                (double)StepCaller.Resolve(JsonNode.Parse("""{"$number":"NaN"}"""), steps)!
            )
        );
        Assert.Equal(
            double.PositiveInfinity,
            (double)StepCaller.Resolve(JsonNode.Parse("""{"$number":"Infinity"}"""), steps)!
        );
        Assert.Equal(
            double.NegativeInfinity,
            (double)StepCaller.Resolve(JsonNode.Parse("""{"$number":"-Infinity"}"""), steps)!
        );
        Assert.Equal(
            TimeSpan.FromMilliseconds(1500),
            StepCaller.Resolve(JsonNode.Parse("""{"seconds":1.5}"""), steps)
        );
        Assert.Equal(5d, StepCaller.Resolve(JsonNode.Parse("5"), steps));
        Assert.Equal(1.5d, StepCaller.Resolve(JsonNode.Parse("1.5"), steps));
        Assert.Equal("beans", StepCaller.Resolve(JsonNode.Parse("\"beans\""), steps));
        Assert.Throws<InvalidOperationException>(() =>
            StepCaller.Resolve(JsonNode.Parse("""{"$number":"zero"}"""), steps)
        );
    }

    [Fact]
    public async Task CallRejectsAnUnknownArgumentName()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StepCaller.CallAsync(
                "op.getAccount",
                JsonNode.Parse("""{"bogus":1}"""),
                null!,
                Steps(),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task AHeaderBindingResolvesFromTheStepOutcome()
    {
        Assert.Empty(
            await HeaderFailuresAsync(
                """{"Idempotency-Key":{"$ref":"s1.error.idempotencyKey"}}""",
                "Idempotency-Key",
                "key-from-error",
                Steps()
            )
        );
        Assert.NotEmpty(
            await HeaderFailuresAsync(
                """{"Idempotency-Key":{"$ref":"s1.error.idempotencyKey"}}""",
                "Idempotency-Key",
                "another-key",
                Steps()
            )
        );
        Assert.NotEmpty(
            await HeaderFailuresAsync(
                """{"Idempotency-Key":{"$ref":"missing.error.idempotencyKey"}}""",
                "Idempotency-Key",
                "key-from-error",
                Steps()
            )
        );
    }

    [Fact]
    public async Task RequiredPlaceholdersMustBePresentAndMatch()
    {
        Assert.Empty(
            await HeaderFailuresAsync(
                """{"X-Api-Key":"$apiKey"}""",
                "X-Api-Key",
                ScriptedClient.ApiKey,
                Steps()
            )
        );
        Assert.NotEmpty(
            await HeaderFailuresAsync("""{"X-Api-Key":"$apiKey"}""", "X-Api-Key", null, Steps())
        );
        Assert.Empty(
            await HeaderFailuresAsync("""{"X-Test":"$any"}""", "X-Test", "some value", Steps())
        );
        Assert.NotEmpty(
            await HeaderFailuresAsync("""{"X-Test":"$any"}""", "X-Test", null, Steps())
        );
        Assert.NotEmpty(
            await HeaderFailuresAsync("""{"X-Test":"$bogus"}""", "X-Test", "some value", Steps())
        );
    }

    private static async Task<List<string>> HeaderFailuresAsync(
        string required,
        string headerName,
        string? headerValue,
        Dictionary<string, object?> steps
    )
    {
        var scenario = JsonNode.Parse(
            $$"""
            {
              "exchanges": [
                {
                  "id": "x1",
                  "request": {
                    "method": "GET",
                    "path": "/account",
                    "headers": { "required": {{required}} }
                  },
                  "reply": { "status": 200, "headers": [] }
                }
              ]
            }
            """
        )!;
        var clock = new VirtualClock(Corpus.ParseTime("2026-12-01T12:00:00Z"), 0);
        var transport = new InProcessTransport(
            scenario,
            clock,
            "/s/inprocess/v1.1",
            ScriptedClient.ApiKey,
            new Seams(),
            steps
        );
        var headers = new List<KeyValuePair<string, string>>();
        if (headerValue is not null)
        {
            headers.Add(new(headerName, headerValue));
        }

        var request = new TransportRequest(
            HttpMethod.Get,
            new Uri("http://127.0.0.1/s/inprocess/v1.1/account"),
            headers,
            null
        );
        using var response = await transport
            .SendAsync(request, 1000, CancellationToken.None)
            .ConfigureAwait(false);
        return transport.Exchanges[0].Failures;
    }
}
