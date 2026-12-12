using System.Collections.Generic;

namespace AlsoAsked.Internal.Configuration;

/// <summary>
/// The SDK's defaults, matching <c>conformance/contract/defaults.json</c>: durations in milliseconds (the webhook
/// tolerance in seconds), sizes in bytes, and the rest counts.
/// </summary>
internal static class Defaults
{
    internal const string LiveBaseUrl = "https://alsoaskedapi.com/v1.1";
    internal const string SandboxBaseUrl = "https://sandbox.alsoaskedapi.com/v1.1";

    internal const double RequestTimeoutSyncPost = 130_000;
    internal const double RequestTimeoutOther = 30_000;
    internal const int MaxRetries = 2;
    internal const double MaxRetryWait = 60_000;
    internal const double WaitTimeout = 1_200_000;
    internal const double BackoffBase = 1000;
    internal const double BackoffCap = 8000;
    internal const double ConflictMinimumWait = 1000;
    internal const double ConflictIntervalCap = 30_000;
    internal const double StartSearchConflictBudget = 15_000;
    internal const double BodyInactivityLimit = 30_000;
    internal const double ServerSynchronousWait = 90_000;
    internal const double AsyncFirstMargin = 10_000;
    internal const double PollInterval = 60_000;
    internal const int BodyExcerptLimit = 500;
    internal const long WebhookMaxBodyBytes = 1_073_741_824;
    internal const int WebhookToleranceSeconds = 300;
    internal const double IdempotencyKeyRetention = 86_400_000;
    internal const double IdempotencyKeyClaimTimeout = 360_000;
    internal const int IterateSearchesCount = 100;

    /// <summary>The jitter added to a Retry-After wait or a 409 wait: a uniform draw up to this many milliseconds.</summary>
    internal const double RetryAfterJitter = 1000;

    internal static IReadOnlyList<double> PollGaps { get; } = [5000, 10_000, 20_000, 40_000];
}
