using System;
using System.Collections.Generic;
using System.Linq;
using AlsoAsked.Internal.Http;
using Xunit;

namespace AlsoAsked.Tests;

public sealed class ResponseMetaTests
{
    private static ResponseMeta Original()
    {
        var reply = new Reply(
            200,
            [
                new("X-Request-Id", "req_1"),
                new("X-AlsoAsked-Credits", "7"),
                new("X-RateLimit-Limit", "200"),
                new("X-RateLimit-Remaining", "199"),
                new("X-RateLimit-Reset", "1796126700"),
            ],
            [],
            default
        );
        return ReplyReader.BuildMeta(reply, "key-1", replayed: false);
    }

    [Theory]
    [InlineData("X-RateLimit-Limit", "9223372036854775808")]
    [InlineData("X-RateLimit-Remaining", "9223372036854775808")]
    [InlineData("X-RateLimit-Reset", "253402300800")]
    [InlineData("X-RateLimit-Reset", "99999999999999999999")]
    public void ARateLimitHeaderOverflowOrUnrepresentableTimeLeavesTheWholeRateLimitOut(
        string name,
        string value
    )
    {
        var meta = Build(("X-RateLimit-Limit", "200"), (name, value));

        Assert.Null(meta.RateLimit);
    }

    [Theory]
    [InlineData("9223372036854775808")]
    [InlineData("-5")]
    [InlineData("1e3")]
    public void CreditsOverflowOrNotDigitsAreMissing(string value) =>
        Assert.Null(Build(("X-AlsoAsked-Credits", value)).Credits);

    [Fact]
    public void LargeHeaderIntegersAndTimesAreKept()
    {
        var meta = Build(
            ("X-AlsoAsked-Credits", "9007199254740992"),
            ("X-RateLimit-Limit", "9007199254740992"),
            ("X-RateLimit-Remaining", "0"),
            ("X-RateLimit-Reset", "253402300799")
        );

        Assert.Equal(9007199254740992, meta.Credits);
        Assert.Equal(9007199254740992, meta.RateLimit!.Limit);
        Assert.Equal(
            DateTimeOffset.Parse(
                "9999-12-31T23:59:59Z",
                System.Globalization.CultureInfo.InvariantCulture
            ),
            meta.RateLimit.ResetAt
        );
    }

    private static ResponseMeta Build(params (string Name, string Value)[] headers) =>
        ReplyReader.BuildMeta(
            new Reply(
                200,
                [
                    .. headers.Select(pair => new KeyValuePair<string, string>(
                        pair.Name,
                        pair.Value
                    )),
                ],
                [],
                default
            ),
            null,
            replayed: false
        );

    [Fact]
    public void WithReplacesOnlyTheValuesGiven()
    {
        var original = Original();

        var changed = original.With(rayId: "ray", idempotencyKey: "key-2", replayed: true);

        Assert.Equal("ray", changed.RayId);
        Assert.Equal("key-2", changed.IdempotencyKey);
        Assert.True(changed.Replayed);
        Assert.Equal(original.RequestId, changed.RequestId);
        Assert.Equal(original.Credits, changed.Credits);
        Assert.Same(original.RateLimit, changed.RateLimit);
        Assert.Null(original.RayId);
    }

    [Fact]
    public void WithAndNoArgumentsKeepsEveryValue()
    {
        var original = Original();

        var copy = original.With();

        Assert.NotSame(original, copy);
        Assert.Equal("key-1", copy.IdempotencyKey);
        Assert.False(copy.Replayed);
        Assert.Equal("req_1", copy.RequestId);
    }
}
