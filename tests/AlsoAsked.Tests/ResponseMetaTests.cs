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
