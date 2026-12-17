using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A virtual wall clock, monotonic clock, sleep and timers for one scenario, as a TimeProvider.</summary>
internal sealed class VirtualClock : TimeProvider
{
    private const double BoundTolerance = 1e-6;
    private readonly List<ScheduledTimer> timers = [];
    private readonly List<double> boundEnds = [];
    private readonly bool realExplicitTimers;
    private int nextId = 1;

    internal VirtualClock(
        double startSeconds,
        double serverOffsetSeconds,
        double sleepOverrunMilliseconds = 0,
        bool realExplicitTimers = false
    )
    {
        SleepOverrun = sleepOverrunMilliseconds;
        this.realExplicitTimers = realExplicitTimers;
        Wall = startSeconds * 1000;
        ServerOffset = serverOffsetSeconds * 1000;
    }

    /// <summary>Gets the wall clock, in milliseconds since the epoch.</summary>
    internal double Wall { get; private set; }

    /// <summary>Gets the monotonic clock, in milliseconds since the scenario started.</summary>
    internal double Mono { get; private set; }

    internal double ServerOffset { get; }

    /// <summary>Gets or sets how late every positive sleep returns, as the scenario's <c>clock.sleepOverrun</c> says.</summary>
    internal double SleepOverrun { get; set; }

    internal List<double> Sleeps { get; } = [];

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => WallTime;

    public override long GetTimestamp() =>
        (long)Math.Round(Mono * TimeSpan.TicksPerMillisecond, MidpointRounding.AwayFromZero);

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(callback);
#else
        if (callback is null)
        {
            throw new ArgumentNullException(nameof(callback));
        }
#endif

        if (period != Timeout.InfiniteTimeSpan)
        {
            throw new NotSupportedException("The conformance clock supports only one-shot timers.");
        }

        var explicitTimer = state is IExplicitTimer;
        if (explicitTimer && realExplicitTimers)
        {
            return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
        }

        var timer = new VirtualTimer(this, callback, state);
        if (dueTime == Timeout.InfiniteTimeSpan)
        {
            return timer;
        }

#if NET6_0_OR_GREATER
        ArgumentOutOfRangeException.ThrowIfLessThan(dueTime, TimeSpan.Zero, nameof(dueTime));
#else
        if (dueTime < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dueTime));
        }
#endif

        var wait = dueTime.TotalMilliseconds;
        if (explicitTimer)
        {
            var passive = new ScheduledTimer(nextId++, Mono + wait, timer.OnDue);
            timer.Attach(passive);
            timers.Add(passive);
            return timer;
        }

        Sleeps.Add(wait);
        var endsAtBound = boundEnds.Any(end => Math.Abs(Mono + wait - end) < BoundTolerance);
        var advance = wait > 0 && !endsAtBound ? wait + SleepOverrun : wait;
        var due = Mono + Math.Max(0, advance);
        var entry = new ScheduledTimer(nextId++, due, timer.OnDue);
        timer.Attach(entry);
        timers.Add(entry);
        AdvanceForTimer(timer, due, state);
        return timer;
    }

    private void Remove(ScheduledTimer entry) => timers.Remove(entry);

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
            var next = NextDue(target);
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
        timers.Add(
            new ScheduledTimer(nextId++, Mono + Math.Max(0, ms - Mono), callback, manual: true)
        );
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

    private ScheduledTimer? NextDue(double target) =>
        timers
            .Where(timer => timer.Due <= target)
            .OrderBy(timer => timer.Due)
            .ThenBy(timer => timer.Id)
            .FirstOrDefault();

    // A sleep is driven to its due time synchronously: there is no wall-clock thread to resume it later.
    private void AdvanceForTimer(VirtualTimer target, double due, object? state)
    {
        while (true)
        {
            if (!target.IsActive)
            {
                return;
            }

            var next = NextDue(due);
            if (next is null)
            {
                MoveTo(due);
                return;
            }

            timers.Remove(next);
            MoveTo(Math.Max(Mono, next.Due));
            next.Callback();
            // A cancellation scheduled on the clock ends the sleep; let the task observe the token before
            // advancing further.
            if (next.Manual)
            {
                return;
            }
        }
    }

    private void MoveTo(double mono)
    {
        Wall += mono - Mono;
        Mono = mono;
    }

    private sealed class ScheduledTimer(int id, double due, Action callback, bool manual = false)
    {
        internal int Id { get; } = id;

        internal double Due { get; } = due;

        internal Action Callback { get; } = callback;

        internal bool Manual { get; } = manual;
    }

    private sealed class VirtualTimer : ITimer
    {
        private readonly VirtualClock clock;
        private readonly TimerCallback callback;
        private readonly object? state;
        private ScheduledTimer? entry;
        private bool disposed;
        private bool active = true;

        internal VirtualTimer(VirtualClock clock, TimerCallback callback, object? state)
        {
            this.clock = clock;
            this.callback = callback;
            this.state = state;
        }

        internal bool IsActive => active && !disposed;

        internal void Attach(ScheduledTimer scheduled) => entry = scheduled;

        internal void OnDue()
        {
            if (!IsActive)
            {
                return;
            }

            active = false;
            entry = null;
            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (disposed)
            {
                return false;
            }

            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new NotSupportedException(
                    "The conformance clock supports only one-shot timers."
                );
            }

            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                RemoveEntry();
                active = false;
                return true;
            }

            throw new NotSupportedException("Changing a conformance timer is not supported.");
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            active = false;
            RemoveEntry();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }

        private void RemoveEntry()
        {
            if (entry is { } scheduled)
            {
                clock.Remove(scheduled);
                entry = null;
            }
        }
    }
}
