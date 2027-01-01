using System.Buffers.Binary;
using System.Numerics;

namespace Audorix.Ruentis.Application.Ai;

/// <summary>The first sound track of a WebM file, also of a video.</summary>
internal sealed class WebMTrack : SoundTrack
{
    private byte[] _head = [];
    private byte[] _entry = [];
    private long _number;
    private double _scale = 1_000_000;

    private WebMTrack(FileWindow file) : base(file, "audio/webm")
    {
    }

    public static WebMTrack? Find(FileWindow file)
    {
        var track = new WebMTrack(file);
        track.Read();
        return track._entry.Length > 0 ? track : null;
    }

    private void Read()
    {
        long cluster = 0, last = 0;
        for (long at = 0; at < File.Length;)
        {
            var start = at;
            var id = Number(ref at, keepMarker: true, out _);
            var size = Number(ref at, keepMarker: false, out var open);
            switch (id)
            {
                case 0x1A45DFA3:
                    _head = File.At(start, checked((int)(at + size - start))).ToArray();
                    break;
                case 0x18538067 or 0x1549A966 or 0x1654AE6B or 0x1F43B675 or 0xA0: // Segment, Info, Tracks, Cluster, BlockGroup: their content follows.
                    continue;
                case 0x2AD7B1:
                    _scale = Unsigned(File.At(at, (int)size));
                    break;
                case 0xAE when _entry.Length == 0:
                    ReadEntry(start, at, checked((int)(at + size - start)));
                    break;
                case 0xE7:
                    cluster = (long)Unsigned(File.At(at, (int)size));
                    break;
                case 0xA3 or 0xA1 when _entry.Length > 0 && !open && size <= File.Length - at: // SimpleBlock, Block
                    var block = at;
                    if (Number(ref block, keepMarker: false, out _) == _number)
                    {
                        last = cluster + BinaryPrimitives.ReadInt16BigEndian(File.At(block, 2));
                        var seconds = Math.Max(0, last * _scale / 1_000_000_000);
                        Seconds = Math.Max(Seconds, seconds + 0.02);
                        Add(new SoundPacket(block + 2, checked((int)(at + size - block - 2)), seconds));
                    }

                    break;
            }

            if (open || size > File.Length - at)
            {
                return; // Cut off.
            }

            at += size;
        }
    }

    private void ReadEntry(long start, long content, int length)
    {
        long number = 0, kind = 0;
        for (var at = content; at < start + length;)
        {
            var id = Number(ref at, keepMarker: true, out _);
            var size = Number(ref at, keepMarker: false, out _);
            if (id is 0xD7 or 0x83)
            {
                var value = (long)Unsigned(File.At(at, (int)size));
                (number, kind) = id == 0xD7 ? (value, kind) : (number, value);
            }

            at += size;
        }

        if (kind == 2)
        {
            (_entry, _number) = (File.At(start, length).ToArray(), number);
        }
    }

    private protected override void Write(Stream part, int first, int end)
    {
        part.Write(_head);
        part.Write([0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]); // A segment of open length.
        var begin = Packets[first].Start;
        using (var info = new MemoryStream())
        {
            Span<byte> number = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(number, (ulong)_scale);
            Element(info, [0x2A, 0xD7, 0xB1], number);
            BinaryPrimitives.WriteDoubleBigEndian(number, (EndOf(end - 1) - begin) * 1_000_000_000 / _scale);
            Element(info, [0x44, 0x89], number);
            Element(info, [0x4D, 0x80], "Ruentis"u8);
            Element(info, [0x57, 0x41], "Ruentis"u8);
            Element(part, [0x15, 0x49, 0xA9, 0x66], info.ToArray());
        }

        Element(part, [0x16, 0x54, 0xAE, 0x6B], _entry);
        var time = new byte[8];
        var relative = new byte[2];
        for (var i = first; i < end;)
        {
            var cluster = Ticks(i);
            using var content = new MemoryStream();
            BinaryPrimitives.WriteInt64BigEndian(time, cluster);
            Element(content, [0xE7], time);
            for (; i < end && Ticks(i) - cluster < 5000; i++)
            {
                using var block = new MemoryStream();
                Length(block, _number);
                BinaryPrimitives.WriteInt16BigEndian(relative, (short)(Ticks(i) - cluster));
                block.Write(relative);
                var packet = Content(i);
                block.WriteByte((byte)(0x80 | (packet[0] & 0x06))); // How packets are put together in a block stays.
                block.Write(packet[1..]);
                Element(content, [0xA3], block.ToArray());
            }

            Element(part, [0x1F, 0x43, 0xB6, 0x75], content.ToArray());
        }

        long Ticks(int packet) => (long)Math.Round((Packets[packet].Start - begin) * 1_000_000_000 / _scale);
    }

    private static void Element(Stream to, ReadOnlySpan<byte> id, ReadOnlySpan<byte> content)
    {
        to.Write(id);
        Length(to, content.Length);
        to.Write(content);
    }

    /// <summary>A number of WebM whose first byte says how long it is.</summary>
    private static void Length(Stream to, long value)
    {
        var length = 1;
        while (value >= (1L << (7 * length)) - 1)
        {
            length++;
        }

        for (var i = length - 1; i >= 0; i--)
        {
            to.WriteByte((byte)((value >> (8 * i)) | (i == length - 1 ? 0x80L >> i : 0)));
        }
    }

    private long Number(ref long at, bool keepMarker, out bool open)
    {
        var first = File.At(at, 1)[0];
        var length = first == 0 ? throw new InvalidDataException() : BitOperations.LeadingZeroCount((uint)first) - 23;
        long value = keepMarker ? first : first & ((1 << (8 - length)) - 1);
        foreach (var next in File.At(at + 1, length - 1))
        {
            value = (value << 8) | next;
        }

        at += length;
        open = !keepMarker && value == (1L << (7 * length)) - 1;
        return value;
    }

    private static ulong Unsigned(ReadOnlySpan<byte> bytes)
    {
        ulong value = 0;
        foreach (var next in bytes)
        {
            value = (value << 8) | next;
        }

        return value;
    }
}
