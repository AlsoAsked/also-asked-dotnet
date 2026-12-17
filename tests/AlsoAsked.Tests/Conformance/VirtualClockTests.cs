using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The virtual clock's timer slack and its exemption for sleeps cut at a call's bound.</summary>
public sealed class VirtualClockTests
{
    [Fact]
    public async Task ASleepThatDoesNotEndAtABoundReturnsWithTheOverrun()
    {
        var clock = new VirtualClock(0, 0, 5);

        await TimeProviderDelay.DelayAsync(clock, 100, CancellationToken.None);

        Assert.Equal(105, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingAtTheWaitTimeoutBoundDoesNotAddTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"waitTimeout":{"seconds":0.2}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await TimeProviderDelay.DelayAsync(clock, 200, CancellationToken.None);

        Assert.Equal(200, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingAtTheDeadlineBoundDoesNotAddTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"deadline":{"seconds":0.3}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await TimeProviderDelay.DelayAsync(clock, 300, CancellationToken.None);

        Assert.Equal(300, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingBeforeTheBoundStillReturnsWithTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"waitTimeout":{"seconds":0.2}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await TimeProviderDelay.DelayAsync(clock, 100, CancellationToken.None);

        Assert.Equal(105, clock.Mono, 6);
    }

    [Fact]
    public async Task CancellingASleepStopsAtTheCancelTime()
    {
        using var source = new CancellationTokenSource();
        var clock = new VirtualClock(0, 0, 5);
        clock.At(50, source.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TimeProviderDelay.DelayAsync(clock, 100, source.Token)
        );

        Assert.Equal(50, clock.Mono, 6);
    }

    [Fact]
    public void TheTimeProviderReportsWallAndMonotonicTimes()
    {
        var clock = new VirtualClock(1796126400, 5);
        var start = clock.GetTimestamp();

        clock.Advance(250, TestContext.Current.CancellationToken);

        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1796126400).AddMilliseconds(250),
            clock.GetUtcNow()
        );
        Assert.Equal(TimeSpan.FromMilliseconds(250), clock.GetElapsedTime(start));
        Assert.Equal(5000, clock.ServerOffset, 6);
    }
}
