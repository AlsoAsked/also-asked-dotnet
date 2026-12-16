using System.IO;
using System.IO.Compression;

namespace AlsoAsked.Internal.Http;

/// <summary>
/// Decodes a gzip body, validating every member's trailer: a stream cut short or corrupt fails, concatenated members
/// decode as one body, and trailing bytes after a complete member are ignored.
/// </summary>
internal static class Gzip
{
    private const int HeaderLength = 10;
    private const int TrailerLength = 8;

    private static readonly uint[] Table = BuildTable();

    /// <summary>Decodes the gzip members in <paramref name="received"/>.</summary>
    /// <param name="received">The body as received, in a buffer that may be longer than the body.</param>
    /// <param name="length">The length of the body in <paramref name="received"/>.</param>
    /// <returns>The decoded bytes; an empty body stays empty.</returns>
    internal static byte[] Decode(byte[] received, int length)
    {
        if (length == 0)
        {
            return [];
        }

        using var output = new MemoryStream();
        var offset = 0;
        while (offset < length)
        {
            if (!IsGzipStart(received, offset, length))
            {
                if (offset == 0)
                {
                    throw Corrupt();
                }

                break;
            }

            offset = DecodeMember(received, offset, length, output);
        }

        return output.ToArray();
    }

    private static bool IsGzipStart(byte[] data, int offset, int length) =>
        offset + 1 < length && data[offset] == 0x1f && data[offset + 1] == 0x8b;

    private static int DecodeMember(byte[] data, int start, int length, MemoryStream output)
    {
        var deflateStart = HeaderEnd(data, start, length);
        var trailerAt = Deflate.End(data, deflateStart, length);
        if (trailerAt > length - TrailerLength)
        {
            throw Corrupt();
        }

        var memberEnd = trailerAt + TrailerLength;
        using var input = new MemoryStream(data, start, memberEnd - start, writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var member = new MemoryStream();
        gzip.CopyTo(member);
        var decoded = member.GetBuffer();
        var decodedLength = (int)member.Length;
        var crc = ReadUInt32(data, trailerAt);
        var size = ReadUInt32(data, trailerAt + 4);
        if (size != unchecked((uint)decodedLength) || crc != Crc32(decoded, decodedLength))
        {
            throw Corrupt();
        }

        output.Write(decoded, 0, decodedLength);
        return memberEnd;
    }

    private static int HeaderEnd(byte[] data, int start, int length)
    {
        if (start > length - HeaderLength || data[start] != 0x1f || data[start + 1] != 0x8b)
        {
            throw Corrupt();
        }

        if (data[start + 2] != 8 || (data[start + 3] & 0xE0) != 0)
        {
            throw Corrupt();
        }

        var index = start + HeaderLength;
        var flags = data[start + 3];
        if ((flags & 0x04) != 0)
        {
            index = SkipExtra(data, index, length);
        }

        if ((flags & 0x08) != 0)
        {
            index = SkipZeroTerminated(data, index, length);
        }

        if ((flags & 0x10) != 0)
        {
            index = SkipZeroTerminated(data, index, length);
        }

        if ((flags & 0x02) != 0)
        {
            index += 2;
        }

        return index <= length ? index : throw Corrupt();
    }

    private static int SkipExtra(byte[] data, int index, int length)
    {
        if (index > length - 2)
        {
            throw Corrupt();
        }

        var size = data[index] | (data[index + 1] << 8);
        index += 2 + size;
        return index <= length ? index : throw Corrupt();
    }

    private static int SkipZeroTerminated(byte[] data, int index, int length)
    {
        while (index < length && data[index] != 0)
        {
            index++;
        }

        if (index >= length)
        {
            throw Corrupt();
        }

        return index + 1;
    }

    private static InvalidDataException Corrupt() => new("The gzip body is cut short or corrupt.");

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
