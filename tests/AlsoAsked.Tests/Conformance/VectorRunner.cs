using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Runs webhook vectors through the raw and the stream forms with the vector's clock.</summary>
internal static class VectorRunner
{
    internal static string Key(JsonNode vector)
    {
        var key = vector.At("signingKey");
        if (key is JsonObject)
        {
            return key.At("key").Str() switch
            {
                "synthetic-1" => Corpus.SyntheticKey(1),
                "synthetic-2" => Corpus.SyntheticKey(2),
                var other => other ?? string.Empty,
            };
        }

        return key.Str() ?? string.Empty;
    }

    internal static byte[] Body(JsonNode vector) =>
        Convert.FromBase64String(vector.At("body").At("base64").Str()!);

    private static IEnumerable<(string Name, string Value)> HeaderPairs(JsonNode vector) =>
        vector
            .At("headers")
            .Items()
            .Select(pair => ((pair as JsonArray)![0].Str()!, (pair as JsonArray)![1].Str()!));

    /// <summary>The vector's headers with one list of values per name, as a server that keeps repeats apart gives them.</summary>
    private static Dictionary<string, List<string>> ListHeaders(JsonNode vector)
    {
        var headers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (name, value) in HeaderPairs(vector))
        {
            if (!headers.TryGetValue(name, out var list))
            {
                list = [];
                headers[name] = list;
            }

            list.Add(value);
        }

        return headers;
    }

    /// <summary>The vector's headers with one string per name; a repeated name is joined, as Node's IncomingMessage does.</summary>
    private static Dictionary<string, string> JoinedHeaders(JsonNode vector) =>
        ListHeaders(vector)
            .ToDictionary(
                pair => pair.Key,
                pair => string.Join(", ", pair.Value),
                StringComparer.Ordinal
            );

    private static object? Settle(Func<WebhookEvent> run)
    {
        try
        {
            return run();
        }
        catch (Exception error)
        {
            return error;
        }
    }

    /// <summary>The raw form with both header shapes a server gives repeated headers; they must agree.</summary>
    private static object? RunRaw(Func<double> now, byte[] body, JsonNode vector, string key)
    {
        var lists = Settle(() =>
            Webhooks.VerifyCore(body, Webhooks.HeaderLookup(ListHeaders(vector)), key, now)
        );
        var joined = Settle(() =>
            Webhooks.VerifyCore(body, Webhooks.HeaderLookup(JoinedHeaders(vector)), key, now)
        );
        var same =
            lists is Exception || joined is Exception
                ? Normaliser.ErrorClass(lists) == Normaliser.ErrorClass(joined)
                : ((WebhookEvent)lists!).EventId == ((WebhookEvent)joined!).EventId;
        if (!same)
        {
            throw new InvalidOperationException(
                $"the list and joined header shapes disagree: {Normaliser.ErrorClass(lists)} and {Normaliser.ErrorClass(joined)}"
            );
        }

        return lists;
    }

    /// <summary>Runs one webhook vector through one form, returning the event or the exception.</summary>
    internal static async Task<VectorOutcome> RunAsync(JsonNode vector, string form)
    {
        var body = Body(vector);
        var key = Key(vector);
        var now = vector.At("now").Num() ?? 0;
        double Now() => now;
        try
        {
            if (form == "raw")
            {
                return new VectorOutcome(RunRaw(Now, body, vector, key), 0, false);
            }

            var chunkBytes = (int)(vector.At("reads").At("chunkBytes").Num() ?? 64 * 1024);
            using var stream = new ChunkedBodyStream(body, chunkBytes);
            var cap = vector.At("maxBodyBytes").Num() is { } max ? (long)max : 1_073_741_824L;
            object? value;
            try
            {
                value = await Webhooks
                    .VerifyStreamAsync(
                        stream,
                        Webhooks.HeaderLookup(JoinedHeaders(vector)),
                        key,
                        cap,
                        Now,
                        CancellationToken.None
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                value = error;
            }

            return new VectorOutcome(value, stream.ChunksRead, stream.SynchronousRead);
        }
        catch (Exception error)
        {
            return new VectorOutcome(error, 0, false);
        }
    }

    /// <summary>A request body that hands out its bytes in chunks, records the chunks read and fails any synchronous read.</summary>
    private sealed class ChunkedBodyStream : Stream
    {
        private readonly byte[] data;
        private readonly int chunkBytes;
        private int offset;

        internal ChunkedBodyStream(byte[] data, int chunkBytes)
        {
            this.data = data;
            this.chunkBytes = chunkBytes;
        }

        internal int ChunksRead { get; private set; }

        internal bool SynchronousRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            SynchronousRead = true;
            throw new NotSupportedException("The webhook body must be read asynchronously.");
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        ) => Task.FromResult(ReadChunk(buffer.AsSpan(offset, count)));

#if !ALSOASKED_NET481
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => new(ReadChunk(buffer.Span));
#endif

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        private int ReadChunk(Span<byte> buffer)
        {
            if (offset >= data.Length)
            {
                return 0;
            }

            ChunksRead++;
            var count = Math.Min(Math.Min(chunkBytes, buffer.Length), data.Length - offset);
            data.AsSpan(offset, count).CopyTo(buffer);
            offset += count;
            return count;
        }
    }
}
