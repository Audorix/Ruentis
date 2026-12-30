using System.Buffers.Binary;

namespace Audorix.Ruentis.Application.Common;

/// <summary>
/// Counts the entries of a ZIP before it is opened (Phase 163). <c>ZipArchive</c> reads the whole list into memory
/// first, and a small file can list millions of entries.
/// </summary>
public static class ZipLimits
{
    private const int EndLength = 22;
    private const int HeaderLength = 46;

    /// <summary>False when the list is longer than <paramref name="maxEntries"/>. A damaged file is left to the reader.</summary>
    public static bool HasAtMost(Stream file, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(file);
        var tail = new byte[(int)Math.Min(file.Length, EndLength + ushort.MaxValue)];
        file.Position = file.Length - tail.Length;
        file.ReadExactly(tail);
        var end = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (end < 0 || tail.Length - end < EndLength)
        {
            return true;
        }

        long start = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (end >= 20 && tail.AsSpan(end - 20).StartsWith("PK\u0006\u0007"u8))
        {
            // ZIP64: the place of the list is in a record of its own.
            var record = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(end - 12));
            if (record >= 0 && record <= file.Length - 56)
            {
                var large = new byte[56];
                file.Position = record;
                file.ReadExactly(large);
                if (start == uint.MaxValue)
                {
                    start = BinaryPrimitives.ReadInt64LittleEndian(large.AsSpan(48));
                }
            }
        }

        var header = new byte[HeaderLength];
        for (long position = start, count = 0; position >= 0 && position <= file.Length - HeaderLength;)
        {
            file.Position = position;
            file.ReadExactly(header);
            if (!header.AsSpan().StartsWith("PK\u0001\u0002"u8))
            {
                break;
            }

            if (++count > maxEntries)
            {
                return false;
            }

            position += HeaderLength + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28))
                + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(30)) + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(32));
        }

        return true;
    }
}
