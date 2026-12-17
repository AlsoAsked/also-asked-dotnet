using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The body inactivity limit holds even over a stream that ignores its cancellation token, as .NET Framework's does.</summary>
public sealed class InactivityStreamTests
{
    private static InactivityStream Wrap(Stream inner, double limit) =>
        WrapWith(inner, limit, TestContext.Current.CancellationToken);

    private static InactivityStream WrapWith(
        Stream inner,
        double limit,
        CancellationToken caller
    ) => new(inner, new Seams { BodyInactivityLimit = limit }, caller);

    [Fact]
    public async Task AReadThatIgnoresItsTokenAndNeverEndsTimesOut()
    {
        using var inner = new ScriptedStream(_ => new TaskCompletionSource<int>().Task);
        using var stream = Wrap(inner, 100);
        var buffer = new byte[16];

        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            stream.ReadAsync(buffer, 0, buffer.Length, TestContext.Current.CancellationToken)
        );

        Assert.Contains("stopped arriving", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAbandonedReadThatFailsLaterLeavesNoUnobservedException()
    {
        var pending = new TaskCompletionSource<int>();
        var unobserved = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        void Record(object? sender, UnobservedTaskExceptionEventArgs args) =>
            unobserved.Add(args.Exception);
        TaskScheduler.UnobservedTaskException += Record;
        try
        {
            using (var inner = new ScriptedStream(_ => pending.Task))
            using (var stream = Wrap(inner, 50))
            {
                await Assert.ThrowsAsync<TimeoutException>(() =>
                    stream.ReadAsync(new byte[8], 0, 8, TestContext.Current.CancellationToken)
                );
            }

            pending.SetException(new IOException("The connection was closed."));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Record;
        }

        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task ACallersCancellationEndsAStuckReadAsACancellationNotATimeout()
    {
        using var inner = new ScriptedStream(_ => new TaskCompletionSource<int>().Task);
        using var source = new CancellationTokenSource();
        using var stream = WrapWith(inner, 30_000, source.Token);
        var read = stream.ReadAsync(new byte[8], 0, 8, TestContext.Current.CancellationToken);

        source.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    [Fact]
    public async Task ACancellationPassedToTheReadEndsAStuckReadToo()
    {
        using var inner = new ScriptedStream(_ => new TaskCompletionSource<int>().Task);
        using var source = new CancellationTokenSource();
        using var stream = Wrap(inner, 30_000);
        var read = stream.ReadAsync(new byte[8], 0, 8, source.Token);

        source.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    [Fact]
    public async Task ASlowReadThatEndsInTimeReturnsItsBytesAndAnInnerCancellationIsATimeout()
    {
        var pending = new TaskCompletionSource<int>();
        using var slow = new ScriptedStream(_ => pending.Task);
        using var stream = Wrap(slow, 30_000);
        var read = stream.ReadAsync(new byte[8], 0, 8, TestContext.Current.CancellationToken);
        pending.SetResult(5);
        Assert.Equal(5, await read);

        using var cancelled = new ScriptedStream(_ =>
            Task.FromException<int>(new TaskCanceledException("The stack's own timeout."))
        );
        using var wrapped = Wrap(cancelled, 30_000);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            wrapped.ReadAsync(new byte[8], 0, 8, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task AReadIntoMemoryGoesThroughTheSameLimit()
    {
        using var inner = new ScriptedStream(_ => new TaskCompletionSource<int>().Task);
        using var stream = Wrap(inner, 50);

#if ALSOASKED_NET481
        await Assert.ThrowsAsync<TimeoutException>(() =>
            stream.ReadAsync(new byte[8], 0, 8, TestContext.Current.CancellationToken)
        );
#else
        await Assert.ThrowsAsync<TimeoutException>(async () =>
            Assert.True(
                await stream.ReadAsync(
                    new byte[8].AsMemory(),
                    TestContext.Current.CancellationToken
                ) >= 0
            )
        );
#endif
    }

    [Fact]
    public void AReadThatIsAlreadyCompleteIsReadSynchronouslyToo()
    {
        using var inner = new ScriptedStream(_ => Task.FromResult(3));
        using var stream = Wrap(inner, 30_000);

        Assert.Equal(3, stream.Read(new byte[8], 0, 8));
        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
    }

    [Fact]
    public async Task AStuckReadTimesOutOnTheInjectedTimeProvidersTimer()
    {
        var clock = new VirtualClock(0, 0);
        var seams = new Seams { Time = clock, BodyInactivityLimit = 100 };
        using var inner = new ScriptedStream(_ => new TaskCompletionSource<int>().Task);
        using var stream = new InactivityStream(
            inner,
            seams,
            TestContext.Current.CancellationToken
        );

        var read = stream.ReadAsync(new byte[16], 0, 16, TestContext.Current.CancellationToken);
        clock.Advance(100, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => read);
        Assert.Contains("stopped arriving", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheUnsupportedStreamMembersThrowAndFlushDoesNothing()
    {
        using var inner = new ScriptedStream(_ => Task.FromResult(0));
        using var stream = Wrap(inner, 30_000);

        Assert.Throws<NotSupportedException>(() => _ = stream.Length);
        Assert.Throws<NotSupportedException>(() => _ = stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
        stream.Flush();
    }

    /// <summary>A stream whose reads are whatever the test says, and which never looks at the token itself.</summary>
    private sealed class ScriptedStream : Stream
    {
        private readonly Func<CancellationToken, Task<int>> read;

        internal ScriptedStream(Func<CancellationToken, Task<int>> read) => this.read = read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        ) => read(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            read(CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
