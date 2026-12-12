using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Configuration;

/// <summary>
/// The internal seams of a client: clock, sleep, randomness, key generation, the body inactivity limit, the
/// transport and observers of each attempt's time-to-headers limit and of the resolved configuration. Only tests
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
    internal Func<string> NewKey { get; set; } = NewUuid4;

    /// <summary>Gets or sets the longest gap without body bytes, in milliseconds.</summary>
    internal double BodyInactivityLimit { get; set; } = Defaults.BodyInactivityLimit;

    /// <summary>Gets or sets the observer of each attempt's time-to-headers limit, in milliseconds.</summary>
    internal Action<double>? OnAttempt { get; set; }

    /// <summary>Gets or sets the observer of the configuration a client resolved.</summary>
    internal Action<ClientConfig>? ObserveConfig { get; set; }

    /// <summary>Gets or sets a transport that replaces the HTTP stack, for tests.</summary>
    internal IAttemptTransport? Transport { get; set; }

    /// <summary>Gets or sets the clock the webhook check reads, in whole seconds since the epoch.</summary>
    internal Func<double>? WebhookNow { get; set; }

    internal static string NewUuid4()
    {
        var bytes = new byte[16];
#if NET6_0_OR_GREATER
        RandomNumberGenerator.Fill(bytes);
#else
        using var generator = RandomNumberGenerator.Create();
        generator.GetBytes(bytes);
#endif
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        var hex = new char[36];
        var position = 0;
        for (var index = 0; index < 16; index++)
        {
            if (index is 4 or 6 or 8 or 10)
            {
                hex[position++] = '-';
            }

            hex[position++] = HexDigit(bytes[index] >> 4);
            hex[position++] = HexDigit(bytes[index] & 0x0F);
        }

        return new string(hex);
    }

    [SuppressMessage(
        "ApiDesign",
        "RS0030:Do not use banned APIs",
        Justification = "This is the real implementation of the clock seam."
    )]
    private static DateTimeOffset RealNow() => DateTimeOffset.UtcNow;

    private static char HexDigit(int value) =>
        (char)(value < 10 ? '0' + value : 'a' + (value - 10));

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
