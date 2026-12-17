using System;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The production seams used when a test doesn't replace them.</summary>
public sealed class SeamsTests
{
    [Fact]
    public async Task TheRealRandomIsInRangeAndAShortSleepCompletes()
    {
        var seams = new Seams();
        var draw = seams.Random();

        Assert.InRange(draw, 0.0, 1.0);
        Assert.True(draw < 1.0);
        Assert.True(Guid.TryParse(seams.NewKey(), out _));
        await TimeProviderDelay.DelayAsync(
            seams.Time,
            0.001,
            TestContext.Current.CancellationToken
        );
    }
}
