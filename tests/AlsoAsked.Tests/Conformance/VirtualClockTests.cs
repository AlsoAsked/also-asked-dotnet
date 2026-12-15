using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The virtual clock's timer slack and its exemption for sleeps cut at a call's bound.</summary>
public sealed class VirtualClockTests
{
    [Fact]
    public async Task ASleepThatDoesNotEndAtABoundReturnsWithTheOverrun()
    {
        var clock = new VirtualClock(0, 0, 5);

        await clock.Sleep(100, CancellationToken.None);

        Assert.Equal(105, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingAtTheWaitTimeoutBoundDoesNotAddTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"waitTimeout":{"seconds":0.2}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await clock.Sleep(200, CancellationToken.None);

        Assert.Equal(200, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingAtTheDeadlineBoundDoesNotAddTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"deadline":{"seconds":0.3}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await clock.Sleep(300, CancellationToken.None);

        Assert.Equal(300, clock.Mono, 6);
    }

    [Fact]
    public async Task ASleepEndingBeforeTheBoundStillReturnsWithTheOverrun()
    {
        var calls = new[] { JsonNode.Parse("""{"args":{"waitTimeout":{"seconds":0.2}}}""") };
        var clock = new VirtualClock(0, 0, 5);
        clock.WatchBounds(calls);

        await clock.Sleep(100, CancellationToken.None);

        Assert.Equal(105, clock.Mono, 6);
    }
}
