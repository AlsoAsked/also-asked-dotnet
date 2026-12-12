using System.IO;
using System.IO.Compression;

namespace AlsoAsked.Internal.Http;

/// <summary>Decodes a gzip body and checks its trailer, which <see cref="GZipStream"/> doesn't.</summary>
internal static class Gzip
{
    private const int HeaderAndTrailerLength = 18;

    private static readonly uint[] Table = BuildTable();

    /// <summary>Decodes one gzip member and fails with <see cref="InvalidDataException"/> when it is cut short or corrupt.</summary>
    /// <param name="compressed">The body as received.</param>
    /// <returns>The decoded bytes; an empty body stays empty.</returns>
    internal static byte[] Decode(byte[] compressed)
    {
        if (compressed.Length == 0)
        {
            return compressed;
        }

        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        var decoded = output.ToArray();
        if (compressed.Length < HeaderAndTrailerLength || !TrailerMatches(compressed, decoded))
        {
            throw new InvalidDataException("The gzip body is cut short or corrupt.");
        }

        return decoded;
    }

    private static bool TrailerMatches(byte[] compressed, byte[] decoded)
    {
        var at = compressed.Length - 8;
        var crc = ReadUInt32(compressed, at);
        var size = ReadUInt32(compressed, at + 4);
        return size == unchecked((uint)decoded.Length) && crc == Crc32(decoded);
    }

    private static uint ReadUInt32(byte[] data, int at) =>
        data[at]
        | ((uint)data[at + 1] << 8)
        | ((uint)data[at + 2] << 16)
        | ((uint)data[at + 3] << 24);

    private static uint Crc32(byte[] data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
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
