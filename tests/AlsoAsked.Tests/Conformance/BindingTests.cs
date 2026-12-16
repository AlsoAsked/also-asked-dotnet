using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Argument bindings of the conformance runner.</summary>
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
}
