using System;
using System.Threading;

namespace AlsoAsked.Internal.Configuration;

/// <summary>Marks a timer that the conformance virtual clock doesn't auto-advance.</summary>
internal interface IExplicitTimer { }

/// <summary>Wraps a one-shot <see cref="TimeProvider"/> timer that isn't a sleep.</summary>
internal sealed class TimerHandle : IDisposable
{
    private readonly ITimer timer;

    private TimerHandle(ITimer timer) => this.timer = timer;

    /// <summary>Starts a one-shot timer on <paramref name="time"/> that calls <paramref name="callback"/> when it fires.</summary>
    internal static TimerHandle Start(TimeProvider time, TimeSpan due, Action callback)
    {
        var state = new TimerState(callback);
        var started = time.CreateTimer(
            static state => ((TimerState)state!).Fire(),
            state,
            due,
            Timeout.InfiniteTimeSpan
        );
        return new TimerHandle(started);
    }

    public void Dispose() => timer.Dispose();

    private sealed class TimerState(Action callback) : IExplicitTimer
    {
        internal void Fire() => callback();
    }
}
