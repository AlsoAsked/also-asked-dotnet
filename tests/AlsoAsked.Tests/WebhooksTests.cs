using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Verifies real signed bodies through every header shape and the stream overloads.</summary>
public sealed class WebhooksTests
{
    private const string SignatureHeader = "X-AlsoAsked-Signature";
    private const string TimestampHeader = "X-AlsoAsked-Timestamp";

    private static readonly string Key = new('a', 96);

    private static byte[] Body => WebhookSigner.SampleBody.ToArray();

    private static Dictionary<string, string> Signed(
        byte[]? body = null,
        string? key = null,
        int ageSeconds = 0
    )
    {
        var headers = WebhookSigner.SignWebhookForTesting(
            body ?? Body,
            key ?? Key,
            DateTimeOffset.UtcNow.AddSeconds(-ageSeconds)
        );
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = headers["x-alsoasked-signature"][0],
            [TimestampHeader] = headers["x-alsoasked-timestamp"][0],
        };
    }

    private static void AssertSample(WebhookEvent webhook)
    {
        Assert.Equal("k3N8y7xBDvJMlXgy19pzKr14jGZamoQg", webhook.EventId);
        Assert.Equal(WebhookFormat.V11, webhook.Format);
        Assert.Equal("k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg", webhook.Search.Id);
        Assert.True(webhook.Search.IsComplete);
    }

    private static WebhookVerificationException Reject(Action action) =>
        Assert.Throws<WebhookVerificationException>(action);

    [Fact]
    public void VerifyTakesAStringDictionary() =>
        AssertSample(Webhooks.Verify(Body, Signed(), Key));

    [Fact]
    public void VerifyTakesAReadOnlyStringDictionary()
    {
        IReadOnlyDictionary<string, string> headers = Signed();
        AssertSample(Webhooks.Verify(Body, headers, Key));
    }

    [Fact]
    public void VerifyTakesArrayAndListValuedDictionaries()
    {
        var arrays = Signed()
            .ToDictionary(
                pair => pair.Key,
                pair => new[] { pair.Value },
                StringComparer.OrdinalIgnoreCase
            );
        var lists = Signed()
            .ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<string>)[pair.Value],
                StringComparer.OrdinalIgnoreCase
            );

        AssertSample(Webhooks.Verify(Body, arrays, Key));
        AssertSample(Webhooks.Verify(Body, lists, Key));
    }

    [Fact]
    public void VerifyTakesAspNetCoreRequestHeaders()
    {
        var context = new DefaultHttpContext();
        foreach (var (name, value) in Signed())
        {
            context.Request.Headers[name] = new StringValues(value);
        }

        AssertSample(Webhooks.Verify(Body, context.Request.Headers, Key));
        IHeaderDictionary dictionary = context.Request.Headers;
        AssertSample(Webhooks.Verify(Body, dictionary, Key));
    }

    [Fact]
    public void VerifyTakesHttpRequestHeaders()
    {
        using var request = new HttpRequestMessage();
        foreach (var (name, value) in Signed())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        AssertSample(Webhooks.Verify(Body, request.Headers, Key));
    }

    [Fact]
    public void VerifyReadsTheFirstValueOfARepeatedHeader()
    {
        var real = Signed();
        var good = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = [real[SignatureHeader], new string('0', 96)],
            [TimestampHeader] = [real[TimestampHeader]],
        };
        var bad = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = [new string('0', 96), real[SignatureHeader]],
            [TimestampHeader] = [real[TimestampHeader]],
        };
        var joined = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = real[SignatureHeader] + ", " + new string('0', 96),
            [TimestampHeader] = real[TimestampHeader],
        };

        AssertSample(Webhooks.Verify(Body, good, Key));
        AssertSample(Webhooks.Verify(Body, joined, Key));
        Assert.Equal(
            WebhookVerificationReason.SignatureMismatch,
            Reject(() => Webhooks.Verify(Body, bad, Key)).Reason
        );
    }

    [Fact]
    public void VerifyMatchesHeaderNamesIgnoringCase()
    {
        var headers = Signed()
            .ToDictionary(
                pair => pair.Key.ToUpperInvariant(),
                pair => pair.Value,
                StringComparer.Ordinal
            );
        AssertSample(Webhooks.Verify(Body, headers, Key));
    }

    [Fact]
    public async Task VerifyAndVerifyAsyncTrimSurroundingSpaceAndTreatBlankAsMissing()
    {
        var real = Signed();
        var padded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = " \t" + real[SignatureHeader] + "\t ",
            [TimestampHeader] = " " + real[TimestampHeader] + "\t",
        };
        var blank = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = " \t ",
            [TimestampHeader] = real[TimestampHeader],
        };
        using var stream = new AsyncOnlyStream(Body, 100);

        AssertSample(Webhooks.Verify(Body, padded, Key));
        AssertSample(
            await Webhooks.VerifyAsync(
                stream,
                padded,
                Key,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            Reject(() => Webhooks.Verify(Body, blank, Key)).Reason
        );
        using var blankStream = new AsyncOnlyStream(Body, 100);
        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            (
                await Assert.ThrowsAsync<WebhookVerificationException>(() =>
                    Webhooks.VerifyAsync(
                        blankStream,
                        blank,
                        Key,
                        cancellationToken: TestContext.Current.CancellationToken
                    )
                )
            ).Reason
        );
    }

    [Fact]
    public void VerifyRejectsMissingAndNullHeaders()
    {
        var missing = Signed();
        missing.Remove(TimestampHeader);
        var nulls = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = null,
            [TimestampHeader] = "1",
        };
        var empty = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = [],
            [TimestampHeader] = ["1"],
        };

        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            Reject(() => Webhooks.Verify(Body, missing, Key)).Reason
        );
        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            Reject(() => Webhooks.Verify(Body, nulls!, Key)).Reason
        );
        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            Reject(() => Webhooks.Verify(Body, empty, Key)).Reason
        );
    }

    [Fact]
    public void VerifyRejectsAChangedBodyAndAChangedSignatureAtBothEnds()
    {
        var changed = Body;
        changed[10] ^= 1;
        Assert.Equal(
            WebhookVerificationReason.SignatureMismatch,
            Reject(() => Webhooks.Verify(changed, Signed(), Key)).Reason
        );
        foreach (var index in new[] { 0, 95 })
        {
            var headers = Signed();
            var signature = headers[SignatureHeader].ToCharArray();
            signature[index] = signature[index] == '0' ? '1' : '0';
            headers[SignatureHeader] = new string(signature);
            Assert.Equal(
                WebhookVerificationReason.SignatureMismatch,
                Reject(() => Webhooks.Verify(Body, headers, Key)).Reason
            );
        }
    }

    [Fact]
    public void VerifyAcceptsAnUppercaseHexSignature()
    {
        var headers = Signed();
        headers[SignatureHeader] = headers[SignatureHeader].ToUpperInvariant();

        AssertSample(Webhooks.Verify(Body, headers, Key));
    }

    [Fact]
    public void VerifyRejectsTheWrongKeyWithoutQuotingIt()
    {
        var other = new string('b', 96);
        var apiKey = "aa-live-notasigningkey";
        var hex = Reject(() => Webhooks.Verify(Body, Signed(), other));
        var api = Reject(() => Webhooks.Verify(Body, Signed(), apiKey));

        Assert.Equal(WebhookVerificationReason.SignatureMismatch, hex.Reason);
        Assert.Equal(WebhookVerificationReason.SignatureMismatch, api.Reason);
        Assert.Contains("raw request body", hex.Message, StringComparison.Ordinal);
        Assert.Contains("API key", api.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(other, hex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(apiKey, api.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not-a-timestamp")]
    [InlineData("179612640a")]
    public void VerifyRejectsATimestampThatIsNotDigits(string timestamp)
    {
        var headers = Signed();
        headers[TimestampHeader] = timestamp;

        var error = Reject(() => Webhooks.Verify(Body, headers, Key));

        Assert.Equal(WebhookVerificationReason.InvalidTimestamp, error.Reason);
    }

    [Fact]
    public void VerifyRejectsAStaleAndAFutureTimestamp()
    {
        foreach (var age in new[] { 400, -400 })
        {
            var error = Reject(() => Webhooks.Verify(Body, Signed(ageSeconds: age), Key));
            Assert.Equal(WebhookVerificationReason.TimestampOutsideTolerance, error.Reason);
        }
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(2_147_483_592L)]
    [InlineData(long.MaxValue)]
    public async Task VerifyAsyncRejectsACapItCannotBufferBeforeReading(long cap)
    {
        using var stream = new AsyncOnlyStream(Body, 100);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            Webhooks.VerifyAsync(stream, Signed(), Key, cap, TestContext.Current.CancellationToken)
        );

        Assert.Equal("maxBodyBytes", error.Argument);
        Assert.Equal(0, stream.Bytes);
    }

    [Fact]
    public async Task VerifyAsyncAcceptsTheLongestCap()
    {
        using var stream = new AsyncOnlyStream(Body, 100);

        var webhook = await Webhooks.VerifyAsync(
            stream,
            Signed(),
            Key,
            2_147_483_591L,
            TestContext.Current.CancellationToken
        );

        AssertSample(webhook);
    }

    [Fact]
    public void VerifyAsyncDefaultsToThe32MiBCap()
    {
        var method = typeof(Webhooks).GetMethod(
            nameof(Webhooks.VerifyAsync),
            [
                typeof(Stream),
                typeof(IEnumerable<KeyValuePair<string, string>>),
                typeof(string),
                typeof(long),
                typeof(CancellationToken),
            ]
        );

        Assert.NotNull(method);
        Assert.Equal(33_554_432L, method.GetParameters()[3].DefaultValue);
    }

    [Fact]
    public void VerifyChecksItsArguments()
    {
        Assert.Throws<InvalidArgumentException>(() =>
            Webhooks.Verify(Body, (Dictionary<string, string>)null!, Key)
        );
        Assert.Throws<InvalidArgumentException>(() =>
            Webhooks.Verify(Body, (Dictionary<string, string[]>)null!, Key)
        );
        Assert.Throws<ConfigurationException>(() => Webhooks.Verify(Body, Signed(), string.Empty));
        Assert.Throws<ConfigurationException>(() => Webhooks.Verify(Body, Signed(), Key + " "));
    }

    [Fact]
    public void VerifyRejectsAnAuthenticBodyThatIsNotAnEvent()
    {
        var body = "[]"u8.ToArray();
        Assert.Throws<WebhookMalformedBodyException>(() =>
            Webhooks.Verify(body, Signed(body), Key)
        );
    }

    [Fact]
    public async Task VerifyAsyncReadsAStreamAsynchronously()
    {
        using var stream = new AsyncOnlyStream(Body, 100);

        var webhook = await Webhooks.VerifyAsync(
            stream,
            Signed(),
            Key,
            cancellationToken: TestContext.Current.CancellationToken
        );

        AssertSample(webhook);
        Assert.True(stream.Reads > 1);
    }

    [Fact]
    public async Task VerifyAsyncTakesAspNetCoreHeadersAndMultiValuedDictionaries()
    {
        var context = new DefaultHttpContext();
        foreach (var (name, value) in Signed())
        {
            context.Request.Headers[name] = new StringValues(value);
        }

        using var first = new AsyncOnlyStream(Body, 4096);
        using var second = new AsyncOnlyStream(Body, 4096);
        var arrays = Signed()
            .ToDictionary(
                pair => pair.Key,
                pair => new[] { pair.Value },
                StringComparer.OrdinalIgnoreCase
            );

        AssertSample(
            await Webhooks.VerifyAsync(
                first,
                context.Request.Headers,
                Key,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        AssertSample(
            await Webhooks.VerifyAsync(
                second,
                arrays,
                Key,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task VerifyAsyncRefusesABodyOverTheCapAndAcceptsOneAtIt()
    {
        var body = Body;
        using var over = new AsyncOnlyStream(body, 1000);
        using var exact = new AsyncOnlyStream(body, 1000);

        var error = await Assert.ThrowsAsync<WebhookBodyTooLargeException>(() =>
            Webhooks.VerifyAsync(
                over,
                Signed(),
                Key,
                body.Length - 1,
                TestContext.Current.CancellationToken
            )
        );
        var webhook = await Webhooks.VerifyAsync(
            exact,
            Signed(),
            Key,
            body.Length,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(body.Length - 1, error.MaxBodyBytes);
        AssertSample(webhook);
        Assert.True(over.Bytes <= body.Length);
    }

    [Fact]
    public async Task VerifyAsyncStopsReadingJustPastTheCap()
    {
        var body = new byte[100_000];
        using var stream = new AsyncOnlyStream(body, 256);

        await Assert.ThrowsAsync<WebhookBodyTooLargeException>(() =>
            Webhooks.VerifyAsync(
                stream,
                Signed(body),
                Key,
                1024,
                TestContext.Current.CancellationToken
            )
        );

        Assert.InRange(stream.Bytes, 1025, 1024 + 256);
        Assert.True(stream.Reads <= 6);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("timestamp")]
    [InlineData("signature")]
    [InlineData("tolerance")]
    public async Task VerifyAsyncChecksTheHeaderWindowBeforeReadingTheBody(string failure)
    {
        var body = new byte[100_000];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (failure != "missing")
        {
            headers = Signed(body, ageSeconds: failure == "tolerance" ? 400 : 0);
        }

        if (failure == "timestamp")
        {
            headers[TimestampHeader] = "not-a-timestamp";
        }
        else if (failure == "signature")
        {
            headers[SignatureHeader] = "not-a-signature";
        }

        using var stream = new AsyncOnlyStream(body, 256);

        var error = await Assert.ThrowsAsync<WebhookVerificationException>(() =>
            Webhooks.VerifyAsync(stream, headers, Key, 1024, TestContext.Current.CancellationToken)
        );

        Assert.Equal(
            failure switch
            {
                "missing" => WebhookVerificationReason.MissingHeader,
                "timestamp" => WebhookVerificationReason.InvalidTimestamp,
                "signature" => WebhookVerificationReason.InvalidSignatureFormat,
                _ => WebhookVerificationReason.TimestampOutsideTolerance,
            },
            error.Reason
        );
        Assert.Equal(0, stream.Bytes);
        Assert.Equal(0, stream.Reads);
    }

    [Fact]
    public void VerifyChecksTimestampFormatThenSignatureFormatThenTolerance()
    {
        var stale = Signed(ageSeconds: 400);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [TimestampHeader] = stale[TimestampHeader],
            [SignatureHeader] = new string('0', 96),
        };

        Assert.Equal(
            WebhookVerificationReason.TimestampOutsideTolerance,
            Reject(() => Webhooks.Verify(Body, headers, Key)).Reason
        );

        headers[SignatureHeader] = "not-a-signature";
        Assert.Equal(
            WebhookVerificationReason.InvalidSignatureFormat,
            Reject(() => Webhooks.Verify(Body, headers, Key)).Reason
        );

        headers[TimestampHeader] = "not-a-timestamp";
        Assert.Equal(
            WebhookVerificationReason.InvalidTimestamp,
            Reject(() => Webhooks.Verify(Body, headers, Key)).Reason
        );
    }

    [Fact]
    public async Task VerifyAsyncChecksItsArgumentsAndHonoursCancellation()
    {
        using var stream = new AsyncOnlyStream(Body, 100);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            Webhooks.VerifyAsync(
                null!,
                Signed(),
                Key,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        await Assert.ThrowsAsync<InvalidArgumentException>(() =>
            Webhooks.VerifyAsync(stream, Signed(), Key, -1, TestContext.Current.CancellationToken)
        );
        await Assert.ThrowsAsync<ConfigurationException>(() =>
            Webhooks.VerifyAsync(
                stream,
                Signed(),
                " ",
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Webhooks.VerifyAsync(stream, Signed(), Key, cancellationToken: cancelled.Token)
        );
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("""{"event_id":"e","id":{"x":1}}""")]
    [InlineData("""{"event_id":12345,"event_type":"search_succeeded","id":"s"}""")]
    [InlineData("""{"event_id":null,"id":"s"}""")]
    [InlineData("""{"event_id":"e","id":12345}""")]
    [InlineData("""{"id":{"x":1}}""")]
    [InlineData("""{"id":"a","id":"b"}""")]
    [InlineData("""{"id":"s","queries":[{"term":"a","term":"b"}]}""")]
    [InlineData("""{"event_id":"e1","event_id":"e2","id":"s"}""")]
    [InlineData("""{"event_id":"e","id":"s","queries":[{"term":"a","term":"b"}]}""")]
    [InlineData("""{"id":"s","queries":5}""")]
    [InlineData("""{"id":"s","queries":[5]}""")]
    [InlineData("""{"id":"s","queries":[{"term":"a","results":"x"}]}""")]
    [InlineData("""{"id":"s","queries":[{"term":"a","results":[1]}]}""")]
    public void VerifyRejectsAnAuthenticBodyThatDoesNotDecode(string text)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(text);

        var error = Assert.Throws<WebhookMalformedBodyException>(() =>
            Webhooks.Verify(body, Signed(body), Key)
        );

        Assert.False(error.Retryable);
    }

    [Fact]
    public void VerifyTreatsANullValueListAsAMissingHeader()
    {
        var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [SignatureHeader] = null!,
            [TimestampHeader] = ["1"],
        };

        Assert.Equal(
            WebhookVerificationReason.MissingHeader,
            Reject(() => Webhooks.Verify(Body, headers, Key)).Reason
        );
    }

    [Fact]
    public void SignerRefusesATimeBefore1970BecauseVerifyNeverAcceptsIt()
    {
        Assert.Throws<InvalidArgumentException>(() =>
            WebhookSigner.SignWebhookForTesting(Body, Key, DateTimeOffset.FromUnixTimeSeconds(-1))
        );
    }

    [Fact]
    public void SignerIsDeterministicAndReturnsLowercaseHeaders()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1_796_126_400);
        var first = WebhookSigner.SignWebhookForTesting(Body, Key, at);
        var second = WebhookSigner.SignWebhookForTesting(Body, Key, at);

        Assert.Equal(
            ["x-alsoasked-signature", "x-alsoasked-timestamp"],
            first.Keys.OrderBy(name => name, StringComparer.Ordinal)
        );
        Assert.Equal(first["x-alsoasked-signature"][0], second["x-alsoasked-signature"][0]);
        Assert.Equal("1796126400", first["x-alsoasked-timestamp"][0]);
        Assert.Matches("^[0-9a-f]{96}$", first["x-alsoasked-signature"][0]);
        Assert.Throws<ConfigurationException>(() =>
            WebhookSigner.SignWebhookForTesting(Body, string.Empty, at)
        );
    }

    [Fact]
    public void SignerSignaturesDependOnBodyKeyAndTime()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1_796_126_400);
        var baseline = WebhookSigner.SignWebhookForTesting(Body, Key, at)["x-alsoasked-signature"][
            0
        ];

        Assert.NotEqual(
            baseline,
            WebhookSigner.SignWebhookForTesting("{}"u8, Key, at)["x-alsoasked-signature"][0]
        );
        Assert.NotEqual(
            baseline,
            WebhookSigner.SignWebhookForTesting(Body, new string('c', 96), at)[
                "x-alsoasked-signature"
            ][0]
        );
        Assert.NotEqual(
            baseline,
            WebhookSigner.SignWebhookForTesting(Body, Key, at.AddSeconds(1))[
                "x-alsoasked-signature"
            ][0]
        );
        Assert.Equal(
            long.Parse(
                WebhookSigner.SignWebhookForTesting(Body, Key, at)["x-alsoasked-timestamp"][0],
                CultureInfo.InvariantCulture
            ),
            at.ToUnixTimeSeconds()
        );
    }

    /// <summary>A body that hands out at most a fixed chunk per read and throws on any synchronous read.</summary>
    private sealed class AsyncOnlyStream : Stream
    {
        private readonly byte[] data;
        private readonly int chunk;

        internal AsyncOnlyStream(byte[] data, int chunk)
        {
            this.data = data;
            this.chunk = chunk;
        }

        internal int Reads { get; private set; }

        internal int Bytes { get; private set; }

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
            throw new InvalidOperationException("The webhook body was read synchronously.");

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(Math.Min(chunk, buffer.Length), data.Length - Bytes);
            if (count <= 0)
            {
                return new ValueTask<int>(0);
            }

            Reads++;
            data.AsMemory(Bytes, count).CopyTo(buffer);
            Bytes += count;
            return new ValueTask<int>(count);
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        ) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
