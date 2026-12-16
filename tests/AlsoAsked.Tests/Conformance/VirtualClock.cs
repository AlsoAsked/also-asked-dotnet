using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A virtual wall clock, monotonic clock, sleep and timers for one scenario, in milliseconds.</summary>
internal sealed class VirtualClock
{
    private const double BoundTolerance = 1e-6;
    private readonly List<Timer> timers = [];
    private readonly List<double> boundEnds = [];
    private int nextId = 1;

    internal VirtualClock(
        double startSeconds,
        double serverOffsetSeconds,
        double sleepOverrunMilliseconds = 0
    )
    {
        SleepOverrun = sleepOverrunMilliseconds;
        Wall = startSeconds * 1000;
        ServerOffset = serverOffsetSeconds * 1000;
    }

    /// <summary>Gets the wall clock, in milliseconds since the epoch.</summary>
    internal double Wall { get; private set; }

    /// <summary>Gets the monotonic clock, in milliseconds since the scenario started.</summary>
    internal double Mono { get; private set; }

    internal double ServerOffset { get; }

    /// <summary>Gets how late every positive sleep returns, as the scenario's <c>clock.sleepOverrun</c> says.</summary>
    internal double SleepOverrun { get; set; }

    internal List<double> Sleeps { get; } = [];

    /// <summary>Records where the wait and deadline bounds of the calls about to start end.</summary>
    internal void WatchBounds(IEnumerable<JsonNode?> calls)
    {
        foreach (var call in calls)
        {
            foreach (var name in new[] { "waitTimeout", "deadline" })
            {
                if (call.At("args").At(name).At("seconds").Num() is { } seconds)
                {
                    boundEnds.Add(Mono + (seconds * 1000));
                }
            }
        }
    }

    internal DateTimeOffset WallTime =>
        new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(
            (long)(Wall * TimeSpan.TicksPerMillisecond)
        );

    /// <summary>Runs the timers due within <paramref name="ms"/>, in order, and stops early when the token cancels.</summary>
    internal void Advance(double ms, CancellationToken token = default)
    {
        var target = Mono + Math.Max(0, ms);
        while (true)
        {
            var next = timers
                .Where(timer => timer.Due <= target)
                .OrderBy(timer => timer.Due)
                .ThenBy(timer => timer.Id)
                .FirstOrDefault();
            if (next is null)
            {
                break;
            }

            timers.Remove(next);
            MoveTo(Math.Max(Mono, next.Due));
            next.Callback();
            if (token.IsCancellationRequested)
            {
                return;
            }
        }

        MoveTo(target);
    }

    /// <summary>Schedules a callback at an absolute virtual time, in milliseconds since the scenario started.</summary>
    internal void At(double ms, Action callback)
    {
        timers.Add(new Timer(nextId++, Mono + Math.Max(0, ms - Mono), callback));
    }

    /// <summary>Returns the time until the earliest bound that hasn't passed, in milliseconds.</summary>
    internal double UntilNextBound()
    {
        var next = double.PositiveInfinity;
        foreach (var end in boundEnds)
        {
            if (end > Mono && end - Mono < next)
            {
                next = end - Mono;
            }
        }

        return next;
    }

    internal Task Sleep(double ms, CancellationToken token)
    {
        var wait = Math.Max(0, ms);
        Sleeps.Add(wait);
        var endsAtBound = boundEnds.Any(end => Math.Abs(Mono + wait - end) < BoundTolerance);
        Advance(wait > 0 && !endsAtBound ? wait + SleepOverrun : wait, token);
        return token.IsCancellationRequested ? Task.FromCanceled(token) : Task.CompletedTask;
    }

    private void MoveTo(double mono)
    {
        Wall += mono - Mono;
        Mono = mono;
    }

    private sealed record Timer(int Id, double Due, Action Callback);
}
