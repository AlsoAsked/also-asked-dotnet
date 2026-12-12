using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A reply body that replays bytes, optionally after a gap and optionally failing part way.</summary>
internal sealed class ScriptedBodyStream : Stream
{
    private readonly byte[] data;
    private readonly VirtualClock clock;
    private readonly Func<double> inactivityLimit;
    private readonly double gap;
    private readonly int failAfter;
    private int position;
    private bool gapDone;

    /// <summary>Creates a body stream.</summary>
    /// <param name="data">The bytes.</param>
    /// <param name="clock">The virtual clock a gap advances.</param>
    /// <param name="inactivityLimit">The body inactivity limit in milliseconds.</param>
    /// <param name="gap">The virtual wait, in milliseconds, before the first byte.</param>
    /// <param name="failAfter">The count of bytes after which a read fails as a reset, or -1 for never.</param>
    internal ScriptedBodyStream(
        byte[] data,
        VirtualClock clock,
        Func<double> inactivityLimit,
        double gap,
        int failAfter
    )
    {
        this.data = data;
        this.clock = clock;
        this.inactivityLimit = inactivityLimit;
        this.gap = gap;
        this.failAfter = failAfter;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadCore(buffer.AsSpan(offset, count), CancellationToken.None);

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return Task.FromResult(ReadCore(buffer.AsSpan(offset, count), cancellationToken));
        }
        catch (Exception error)
        {
            return Task.FromException<int>(error);
        }
    }

#if !ALSOASKED_NET481
    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return new ValueTask<int>(ReadCore(buffer.Span, cancellationToken));
        }
        catch (Exception error)
        {
            return ValueTask.FromException<int>(error);
        }
    }
#endif

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    private int ReadCore(Span<byte> buffer, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!gapDone && gap > 0 && data.Length > 0)
        {
            gapDone = true;
            var limit = inactivityLimit();
            clock.Advance(Math.Min(gap, limit), token);
            token.ThrowIfCancellationRequested();
            if (gap >= limit)
            {
                throw new TimeoutException(
                    "The scripted body gap passed the body inactivity limit."
                );
            }
        }

        if (failAfter >= 0 && position >= failAfter)
        {
            throw new IOException("scripted truncated body");
        }

        var end = failAfter >= 0 ? Math.Min(failAfter, data.Length) : data.Length;
        var count = Math.Min(Math.Min(buffer.Length, 8192), end - position);
        if (count <= 0)
        {
            return 0;
        }

        data.AsSpan(position, count).CopyTo(buffer);
        position += count;
        return count;
    }
}
