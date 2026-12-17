using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Configuration;

namespace AlsoAsked.Internal.Requests;

/// <summary>A bound on the time a call may take, on the monotonic clock.</summary>
internal sealed class Bound
{
    private readonly TimeProvider time;
    private readonly long start;
    private readonly TimeSpan duration;

    internal Bound(double milliseconds, TimeProvider time)
    {
        this.time = time;
        start = time.GetTimestamp();
        duration = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
    }

    /// <summary>Returns the milliseconds left, never below zero.</summary>
    internal double Remaining() =>
        Math.Max(0, (duration - time.GetElapsedTime(start)).TotalMilliseconds);

    /// <summary>Returns whether no time is left.</summary>
    internal bool Expired() => Remaining() <= 0;
}

/// <summary>What the policy decides for one response.</summary>
internal enum ActionKind
{
    Done,
    Raise,
    Retry,
}

/// <summary>
/// The policy's decision, with the retry's kind and how long it sleeps. The delay takes the jitter draw as its
/// argument, so the draw is made only for an attempt that retries.
/// </summary>
internal readonly record struct PolicyAction(
    ActionKind Kind,
    Func<double, double>? DelayFor = null,
    bool Ambiguous = false,
    bool Conflict = false,
    bool RateLimited = false
);

/// <summary>What the policy reads from a response.</summary>
internal readonly record struct Classification(
    int Status,
    string? TypedStatus,
    bool IsPost,
    bool Poll,
    double? RetryAfter,
    int RetryNumber,
    int RateLimitRun,
    int ConflictAttempt,
    double MaxRetryWait
);

/// <summary>The contract's retry policy (CONTRACT.md: Retries, timeouts and deadlines).</summary>
internal static class Policy
{
    /// <summary>
    /// Returns whether a 5xx (500 through 599) status is retried. 525 and 526 are Cloudflare's failed TLS handshake
    /// and invalid certificate toward the origin: a retry meets the same fault, so they are raised at once.
    /// </summary>
    internal static bool IsRetryableServerStatus(int status) =>
        status >= 500 && status <= 599 && status != 525 && status != 526;

    /// <summary>Returns the jittered exponential backoff for a 1-based retry number, in milliseconds.</summary>
    internal static double Backoff(int retryNumber, double draw)
    {
        var cap = Math.Min(
            Defaults.BackoffCap,
            Defaults.BackoffBase * Math.Pow(2, retryNumber - 1)
        );
        return cap * (0.5 + (0.5 * draw));
    }

    /// <summary>Classifies one response; a retry's delay is given the jitter draw, a value in [0, 1), when it is slept.</summary>
    internal static PolicyAction Classify(Classification input)
    {
        var status = input.Status;
        if (status is >= 200 and < 300)
        {
            return new PolicyAction(ActionKind.Done);
        }

        if (status is >= 300 and < 400)
        {
            return new PolicyAction(ActionKind.Raise);
        }

        if (status == 409 && input.IsPost && input.TypedStatus == "idempotency_key_in_progress")
        {
            var raw =
                Math.Max(input.RetryAfter ?? 0, Defaults.ConflictMinimumWait)
                * Math.Pow(2, input.ConflictAttempt - 1);
            return new PolicyAction(
                ActionKind.Retry,
                draw =>
                    Math.Min(raw, Defaults.ConflictIntervalCap)
                    + (draw * Defaults.RetryAfterJitter),
                Ambiguous: true,
                Conflict: true
            );
        }

        if (status == 429)
        {
            if (!input.Poll && input.RetryAfter is { } wait && wait > input.MaxRetryWait)
            {
                return new PolicyAction(ActionKind.Raise);
            }

            Func<double, double> delay = input.RetryAfter is { } retryAfter
                ? draw => retryAfter + (draw * Defaults.RetryAfterJitter)
                : draw => Backoff(input.Poll ? input.RateLimitRun : input.RetryNumber, draw);
            return new PolicyAction(ActionKind.Retry, delay, RateLimited: true);
        }

        if (IsRetryableServerStatus(status))
        {
            return new PolicyAction(
                ActionKind.Retry,
                draw => Backoff(input.RetryNumber, draw),
                Ambiguous: input.IsPost && input.TypedStatus != "internal_server"
            );
        }

        return new PolicyAction(ActionKind.Raise);
    }

    /// <summary>Cuts a sleep at the earliest active bound; null entries are inactive.</summary>
    internal static (double Sleep, bool Cut) BoundedDelay(
        double delay,
        IReadOnlyList<Bound?> bounds
    )
    {
        double? remaining = null;
        foreach (var bound in bounds)
        {
            if (bound is null)
            {
                continue;
            }

            var left = bound.Remaining();
            remaining = remaining is null ? left : Math.Min(remaining.Value, left);
        }

        if (remaining is { } limit && delay >= limit)
        {
            return (Math.Max(0, limit), true);
        }

        return (delay, false);
    }
}
