using System.IO;
using System.IO.Compression;

namespace AlsoAsked.Internal.Http;

/// <summary>Decodes a gzip body and checks its trailer, which <see cref="GZipStream"/> doesn't.</summary>
internal static class Gzip
{
    private const int HeaderAndTrailerLength = 18;

    private static readonly uint[] Table = BuildTable();

    /// <summary>Decodes one gzip member and fails with <see cref="InvalidDataException"/> when it is cut short or corrupt.</summary>
    /// <param name="received">The body as received, in a buffer that may be longer than the body.</param>
    /// <param name="length">The length of the body in <paramref name="received"/>.</param>
    /// <returns>The decoded bytes; an empty body stays empty.</returns>
    internal static byte[] Decode(byte[] received, int length)
    {
        if (length == 0)
        {
            return [];
        }

        using var input = new MemoryStream(received, 0, length, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        var decoded = output.GetBuffer();
        var decodedLength = (int)output.Length;
        if (
            length < HeaderAndTrailerLength
            || !TrailerMatches(received, length, decoded, decodedLength)
        )
        {
            throw new InvalidDataException("The gzip body is cut short or corrupt.");
        }

        return output.ToArray();
    }

    private static bool TrailerMatches(
        byte[] compressed,
        int length,
        byte[] decoded,
        int decodedLength
    )
    {
        var at = length - 8;
        var crc = ReadUInt32(compressed, at);
        var size = ReadUInt32(compressed, at + 4);
        return size == unchecked((uint)decodedLength) && crc == Crc32(decoded, decodedLength);
    }

    private static uint ReadUInt32(byte[] data, int at) =>
        data[at]
        | ((uint)data[at + 1] << 8)
        | ((uint)data[at + 2] << 16)
        | ((uint)data[at + 3] << 24);

    private static uint Crc32(byte[] data, int length)
    {
        var crc = uint.MaxValue;
        for (var index = 0; index < length; index++)
        {
            crc = Table[(crc ^ data[index]) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
