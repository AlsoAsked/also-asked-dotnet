using System;
using System.Diagnostics.CodeAnalysis;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Configuration;

/// <summary>
/// The internal seams of a client: time, randomness, key generation, the body inactivity limit, the transport and
/// the probe a test installs. Only tests replace them; none is public API.
/// </summary>
internal sealed class Seams
{
    /// <summary>Gets or sets the clock, monotonic time and timer source.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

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
