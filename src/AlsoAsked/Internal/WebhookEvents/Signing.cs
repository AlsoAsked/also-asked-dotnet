using System;
using System.Security.Cryptography;
using System.Text;
#if !NET6_0_OR_GREATER
using System.Buffers;
using System.Runtime.CompilerServices;
#endif

namespace AlsoAsked.Internal.WebhookEvents;

/// <summary>The webhook signature: HMAC-SHA384 over the body, a dot and the timestamp.</summary>
internal static class Signing
{
    internal const string SignatureHeader = "X-AlsoAsked-Signature";
    internal const string TimestampHeader = "X-AlsoAsked-Timestamp";

#if !NET6_0_OR_GREATER
    private const int MacChunkLength = 81_920;
#endif

    /// <summary>
    /// Rejects a signing key that is empty or whose first or last character is a space or outside printable ASCII
    /// (a control character, a byte order mark): the same set in every SDK, not the language's trim.
    /// </summary>
    internal static void ValidateSigningKey(string? signingKey)
    {
        if (
            string.IsNullOrEmpty(signingKey)
            || !IsPrintable(signingKey![0])
            || !IsPrintable(signingKey[signingKey.Length - 1])
        )
        {
            throw new ConfigurationException(
                "The webhook signing key is empty, or starts or ends with a space or a character outside printable ASCII."
            );
        }
    }

    private static bool IsPrintable(char character) => character is > ' ' and <= '~';

    /// <summary>Returns the signature of a body as lowercase hexadecimal.</summary>
    internal static string Sign(ReadOnlySpan<byte> body, string signingKey, string timestamp)
    {
        var mac = Mac(body, signingKey, timestamp);
        var builder = new StringBuilder(mac.Length * 2);
        foreach (var value in mac)
        {
            builder.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    /// <summary>Returns whether the signature (96 hexadecimal characters) matches the body, in constant time.</summary>
    internal static bool Matches(
        ReadOnlySpan<byte> body,
        string signingKey,
        string timestamp,
        string signatureHex
    )
    {
        var expected = Mac(body, signingKey, timestamp);
        var given = new byte[48];
        for (var index = 0; index < 48; index++)
        {
            given[index] = (byte)(
                (HexValue(signatureHex[index * 2]) << 4) | HexValue(signatureHex[(index * 2) + 1])
            );
        }

        return FixedTimeEquals(expected, given);
    }

    private static byte[] Mac(ReadOnlySpan<byte> body, string signingKey, string timestamp)
    {
        var key = Encoding.UTF8.GetBytes(signingKey);
        using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA384, key);
#if NET6_0_OR_GREATER
        hash.AppendData(body);
        hash.AppendData("."u8);
#else
        var chunk = ArrayPool<byte>.Shared.Rent(MacChunkLength);
        try
        {
            for (var offset = 0; offset < body.Length; offset += MacChunkLength)
            {
                var length = Math.Min(MacChunkLength, body.Length - offset);
                body.Slice(offset, length).CopyTo(chunk);
                hash.AppendData(chunk, 0, length);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        hash.AppendData(new[] { (byte)'.' });
#endif
        hash.AppendData(Encoding.ASCII.GetBytes(timestamp));
        return hash.GetHashAndReset();
    }

    private static int HexValue(char value) =>
        value switch
        {
            >= '0' and <= '9' => value - '0',
            >= 'a' and <= 'f' => value - 'a' + 10,
            _ => value - 'A' + 10,
        };

#if NET6_0_OR_GREATER
    private static bool FixedTimeEquals(byte[] left, byte[] right) =>
        CryptographicOperations.FixedTimeEquals(left, right);
#else
    // netstandard2.0 has no public constant-time compare, so this loop has no early exit and isn't inlined or
    // optimised into one.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static bool FixedTimeEquals(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        var difference = 0;
        for (var index = 0; index < left.Length; index++)
        {
            difference |= left[index] ^ right[index];
        }

        return difference == 0;
    }
#endif
}
