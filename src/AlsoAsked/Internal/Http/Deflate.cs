using System;
using System.Collections.Generic;
using System.IO;

namespace AlsoAsked.Internal.Http;

/// <summary>Finds where a raw DEFLATE stream ends, so a gzip member's trailer can be read without guessing.</summary>
internal static class Deflate
{
    private static readonly int[] LengthExtra =
    [
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        1,
        1,
        1,
        1,
        2,
        2,
        2,
        2,
        3,
        3,
        3,
        3,
        4,
        4,
        4,
        4,
        5,
        5,
        5,
        5,
        0,
    ];

    private static readonly int[] DistanceExtra =
    [
        0,
        0,
        0,
        0,
        1,
        1,
        2,
        2,
        3,
        3,
        4,
        4,
        5,
        5,
        6,
        6,
        7,
        7,
        8,
        8,
        9,
        9,
        10,
        10,
        11,
        11,
        12,
        12,
        13,
        13,
    ];

    private static readonly int[] CodeLengthOrder =
    [
        16,
        17,
        18,
        0,
        8,
        7,
        9,
        6,
        10,
        5,
        11,
        4,
        12,
        3,
        13,
        2,
        14,
        1,
        15,
    ];

    private static readonly Huffman FixedLiterals = BuildFixedLiterals();
    private static readonly Huffman FixedDistances = BuildFixedDistances();

    /// <summary>Returns the byte position after the final DEFLATE block that starts at <paramref name="start"/>.</summary>
    internal static int End(byte[] data, int start, int length)
    {
        var bits = new BitReader(data, start, length);
        int type;
        bool final;
        do
        {
            final = bits.ReadBits(1) == 1;
            type = bits.ReadBits(2);
            switch (type)
            {
                case 0:
                    StoredBlock(bits);
                    break;
                case 1:
                    Block(bits, FixedLiterals, FixedDistances);
                    break;
                case 2:
                    DynamicBlock(bits);
                    break;
                default:
                    throw Corrupt();
            }
        } while (!final);

        bits.AlignToByte();
        return bits.BytePosition;
    }

    private static void StoredBlock(BitReader bits)
    {
        bits.AlignToByte();
        var size = bits.ReadBits(16);
        var complement = bits.ReadBits(16);
        if ((size ^ complement) != 0xFFFF)
        {
            throw Corrupt();
        }

        bits.SkipBytes(size);
    }

    private static void DynamicBlock(BitReader bits)
    {
        var literals = bits.ReadBits(5) + 257;
        var distances = bits.ReadBits(5) + 1;
        var codeLengths = bits.ReadBits(4) + 4;
        var lengths = new int[19];
        for (var index = 0; index < codeLengths; index++)
        {
            lengths[CodeLengthOrder[index]] = bits.ReadBits(3);
        }

        var lengthTree = Huffman.Build(lengths);
        var all = new int[literals + distances];
        ReadCodeLengths(bits, lengthTree, all);
        var literalTree = Huffman.Build(all, 0, literals);
        var distanceTree = Huffman.Build(all, literals, distances);
        Block(bits, literalTree, distanceTree);
    }

    private static void ReadCodeLengths(BitReader bits, Huffman tree, int[] lengths)
    {
        var index = 0;
        while (index < lengths.Length)
        {
            var symbol = tree.Decode(bits);
            if (symbol < 16)
            {
                lengths[index++] = symbol;
                continue;
            }

            var repeat = symbol switch
            {
                16 => bits.ReadBits(2) + 3,
                17 => bits.ReadBits(3) + 3,
                18 => bits.ReadBits(7) + 11,
                _ => throw Corrupt(),
            };
            if (symbol == 16)
            {
                if (index == 0)
                {
                    throw Corrupt();
                }

                var previous = lengths[index - 1];
                Repeat(lengths, ref index, repeat, previous);
            }
            else
            {
                Repeat(lengths, ref index, repeat, 0);
            }
        }
    }

    private static void Repeat(int[] lengths, ref int index, int count, int value)
    {
        if (index + count > lengths.Length)
        {
            throw Corrupt();
        }

        for (var offset = 0; offset < count; offset++)
        {
            lengths[index++] = value;
        }
    }

    private static void Block(BitReader bits, Huffman literals, Huffman distances)
    {
        while (true)
        {
            var symbol = literals.Decode(bits);
            if (symbol < 256)
            {
                continue;
            }

            if (symbol == 256)
            {
                return;
            }

            if (symbol > 285)
            {
                throw Corrupt();
            }

            bits.ReadBits(LengthExtra[symbol - 257]);
            var distance = distances.Decode(bits);
            if (distance > 29)
            {
                throw Corrupt();
            }

            bits.ReadBits(DistanceExtra[distance]);
        }
    }

    private static Huffman BuildFixedLiterals()
    {
        var lengths = new int[288];
        for (var index = 0; index < lengths.Length; index++)
        {
            lengths[index] = index switch
            {
                <= 143 => 8,
                <= 255 => 9,
                <= 279 => 7,
                _ => 8,
            };
        }

        return Huffman.Build(lengths);
    }

    private static Huffman BuildFixedDistances()
    {
        var lengths = new int[32];
        for (var index = 0; index < lengths.Length; index++)
        {
            lengths[index] = 5;
        }

        return Huffman.Build(lengths);
    }

    private static InvalidDataException Corrupt() => new("The gzip body is cut short or corrupt.");

    private sealed class BitReader
    {
        private readonly byte[] data;
        private readonly int length;
        private int position;
        private int current;
        private int bitsLeft;

        internal BitReader(byte[] data, int start, int length)
        {
            this.data = data;
            this.length = length;
            position = start;
        }

        internal int BytePosition => position;

        internal int ReadBits(int count)
        {
            var value = 0;
            for (var index = 0; index < count; index++)
            {
                if (bitsLeft == 0)
                {
                    if (position >= length)
                    {
                        throw Corrupt();
                    }

                    current = data[position++];
                    bitsLeft = 8;
                }

                value |= (current & 1) << index;
                current >>= 1;
                bitsLeft--;
            }

            return value;
        }

        internal void AlignToByte()
        {
            bitsLeft = 0;
        }

        internal void SkipBytes(int count)
        {
            if (count < 0 || count > length - position)
            {
                throw Corrupt();
            }

            position += count;
        }
    }

    private sealed class Huffman
    {
        private readonly Dictionary<int, int> symbols;
        private readonly int maxBits;

        private Huffman(Dictionary<int, int> symbols, int maxBits)
        {
            this.symbols = symbols;
            this.maxBits = maxBits;
        }

        internal static Huffman Build(int[] lengths, int offset = 0, int count = -1)
        {
            count = count < 0 ? lengths.Length - offset : count;
            var longest = 0;
            for (var index = 0; index < count; index++)
            {
                longest = Math.Max(longest, lengths[offset + index]);
            }

            var counts = new int[longest + 1];
            for (var index = 0; index < count; index++)
            {
                counts[lengths[offset + index]]++;
            }

            counts[0] = 0;
            var next = new int[longest + 1];
            var code = 0;
            for (var bits = 1; bits <= longest; bits++)
            {
                code = (code + counts[bits - 1]) << 1;
                next[bits] = code;
            }

            var table = new Dictionary<int, int>();
            for (var index = 0; index < count; index++)
            {
                var length = lengths[offset + index];
                if (length == 0)
                {
                    continue;
                }

                if (length > 15)
                {
                    throw Corrupt();
                }

                table[(length << 16) | Reverse(next[length]++, length)] = index;
            }

            return new Huffman(table, longest);
        }

        internal int Decode(BitReader bits)
        {
            var code = 0;
            for (var length = 1; length <= maxBits; length++)
            {
                code |= bits.ReadBits(1) << (length - 1);
                if (symbols.TryGetValue((length << 16) | code, out var symbol))
                {
                    return symbol;
                }
            }

            throw Corrupt();
        }

        private static int Reverse(int code, int length)
        {
            var reversed = 0;
            for (var bit = 0; bit < length; bit++)
            {
                reversed = (reversed << 1) | ((code >> bit) & 1);
            }

            return reversed;
        }
    }
}
