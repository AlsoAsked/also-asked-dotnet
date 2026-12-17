using System;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Internal.Configuration;

/// <summary>Calls the platform's <see cref="TimeProvider"/> delay without a hand-written timer.</summary>
internal static class Timing
{
    internal static Task DelayAsync(
        TimeProvider time,
        double milliseconds,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (milliseconds <= 0)
        {
            return Task.CompletedTask;
        }

        var delay = TimeSpan.FromMilliseconds(milliseconds);
#if NET8_0_OR_GREATER
        return Task.Delay(delay, time, cancellationToken);
#else
        return time.Delay(delay, cancellationToken);
#endif
    }
}
