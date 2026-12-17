using System;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Internal.Configuration;

/// <summary>Marks a delay's state so a virtual TimeProvider can stop advancing when its token cancels.</summary>
internal interface ICancellableTimeProviderDelay
{
    public bool IsCancelled { get; }
}

/// <summary>Waits through a TimeProvider without relying on a platform-specific Task.Delay overload.</summary>
internal static class TimeProviderDelay
{
    internal static async Task DelayAsync(
        TimeProvider timeProvider,
        double milliseconds,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (milliseconds <= 0)
        {
            return;
        }

        // A single timer can't outlive the platform timer's maximum delay, so a longer wait is a loop of slices.
        var remaining = milliseconds;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(remaining, int.MaxValue - 1d);
            await DelaySliceAsync(timeProvider, TimeSpan.FromMilliseconds(slice), cancellationToken)
                .ConfigureAwait(false);
            remaining -= slice;
        }
    }

    private static async Task DelaySliceAsync(
        TimeProvider timeProvider,
        TimeSpan delay,
        CancellationToken cancellationToken
    )
    {
        var state = new DelayState(cancellationToken);
        using var registration = cancellationToken.Register(
            static state => ((DelayState)state!).Cancel(),
            state
        );
        var timer = timeProvider.CreateTimer(
            static state => ((DelayState)state!).Complete(),
            state,
            delay,
            Timeout.InfiniteTimeSpan
        );
        try
        {
            await state.Task.ConfigureAwait(false);
        }
        finally
        {
            timer.Dispose();
        }
    }

    private sealed class DelayState : ICancellableTimeProviderDelay
    {
        private readonly TaskCompletionSource<bool> completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly CancellationToken token;

        internal DelayState(CancellationToken token) => this.token = token;

        internal Task Task => completion.Task;

        internal bool IsCancelled { get; private set; }

        bool ICancellableTimeProviderDelay.IsCancelled => IsCancelled;

        internal void Complete() => completion.TrySetResult(true);

        internal void Cancel()
        {
            IsCancelled = true;
            completion.TrySetCanceled(token);
        }
    }
}
