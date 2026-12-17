using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Configuration;

/// <summary>
/// The internal seams of a client: clock, sleep, randomness, key generation, the body inactivity limit, the
/// transport and the probe a test installs. Only tests
/// replace them; none is public API.
/// </summary>
internal sealed class Seams
{
    private static readonly double TicksToMilliseconds = 1000d / Stopwatch.Frequency;

    /// <summary>Gets or sets the wall clock.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = RealNow;

    /// <summary>Gets or sets the monotonic clock, in milliseconds.</summary>
    internal Func<double> Monotonic { get; set; } =
        static () => Stopwatch.GetTimestamp() * TicksToMilliseconds;

    /// <summary>Gets or sets the sleep, in milliseconds; it ends early with a cancellation.</summary>
    internal Func<double, CancellationToken, Task> Sleep { get; set; } = RealSleepAsync;

    /// <summary>Gets or sets a uniform value in [0, 1).</summary>
    internal Func<double> Random { get; set; } = RealRandom;

    /// <summary>Gets or sets the generator of idempotency keys.</summary>
    internal Func<string> NewKey { get; set; } = static () => Guid.NewGuid().ToString();

    /// <summary>Gets or sets the longest gap without body bytes, in milliseconds.</summary>
    internal double BodyInactivityLimit { get; set; } = Defaults.BodyInactivityLimit;

    /// <summary>Gets or sets the observer a test installs; null in production.</summary>
    internal ITestProbe? Probe { get; set; }

    /// <summary>Gets or sets a transport that replaces the HTTP stack, for tests.</summary>
    internal IAttemptTransport? Transport { get; set; }

    [SuppressMessage(
        "ApiDesign",
        "RS0030:Do not use banned APIs",
        Justification = "This is the real implementation of the clock seam."
    )]
    private static DateTimeOffset RealNow() => DateTimeOffset.UtcNow;

    private static async Task RealSleepAsync(
        double milliseconds,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (milliseconds <= 0)
        {
            return;
        }

        // Task.Delay takes at most int.MaxValue milliseconds; a longer wait is a loop of the longest.
        var remaining = milliseconds;
        while (remaining > 0)
        {
            var slice = Math.Min(remaining, int.MaxValue - 1d);
            await Task.Delay(TimeSpan.FromMilliseconds(slice), cancellationToken)
                .ConfigureAwait(false);
            remaining -= slice;
        }
    }

    private static double RealRandom() => ThreadRandom.Next();

    private static class ThreadRandom
    {
        // A non-cryptographic source: jitter and backoff only, never keys.
        [ThreadStatic]
        private static Random? random;

        [SuppressMessage(
            "Security",
            "CA5394:Do not use insecure randomness",
            Justification = "Jitter and backoff only, never a key."
        )]
        internal static double Next()
        {
            random ??= new Random(Guid.NewGuid().GetHashCode());
            return random.NextDouble();
        }
    }
}
