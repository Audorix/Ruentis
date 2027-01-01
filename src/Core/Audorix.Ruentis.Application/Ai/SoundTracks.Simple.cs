using System.Buffers.Binary;

namespace Audorix.Ruentis.Application.Ai;

/// <summary>Uncompressed sound, in steps of a tenth of a second.</summary>
internal sealed class WavTrack : SoundTrack
{
    private readonly byte[] _format = [];

    public WavTrack(FileWindow file) : base(file, "audio/wav")
    {
        for (long at = 12; at + 8 <= file.Length;)
        {
            var head = file.At(at, 8);
            var (isFormat, isData) = (head.StartsWith("fmt "u8), head.StartsWith("data"u8));
            long size = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            at += 8;
            if (isFormat)
            {
                _format = file.At(at, (int)Math.Min(size, 1024)).ToArray();
            }
            else if (isData)
            {
                double rate = BinaryPrimitives.ReadUInt32LittleEndian(_format.AsSpan(8));
                int block = Math.Max((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(_format.AsSpan(12)));
                var step = Math.Max(block, (int)(rate / 10) / block * block);

                // Recorders that write while recording leave the size open.
                var end = at + Math.Min(size is 0 ? long.MaxValue : size, file.Length - at);
                for (var next = at; next < end; next += step)
                {
                    Add(new SoundPacket(next, (int)Math.Min(step, end - next), (next - at) / rate));
                }

                Seconds = Math.Max(Seconds, (end - at) / rate);
                return;
            }

            at += size + (size & 1);
        }

        throw new InvalidDataException();
    }

    private protected override double Loudness(int packet)
    {
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(_format.AsSpan(14));
        var content = Content(packet);
        double sum = 0;
        for (var i = (bits / 8) - 2; bits is 16 or 24 && i + 2 <= content.Length; i += bits / 8)
        {
            sum += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(content[i..])); // The two bytes that matter most.
        }

        for (var i = 0; bits == 8 && i < content.Length; i++)
        {
            sum += Math.Abs(content[i] - 128);
        }

        return sum / Math.Max(1, content.Length);
    }

    private protected override void Write(Stream part, int first, int end)
    {
        var size = (int)(Packets[end - 1].Offset + Packets[end - 1].Size - Packets[first].Offset);
        Span<byte> number = stackalloc byte[4];
        part.Write("RIFF"u8);
        BinaryPrimitives.WriteInt32LittleEndian(number, 20 + _format.Length + size);
        part.Write(number);
        part.Write("WAVEfmt "u8);
        BinaryPrimitives.WriteInt32LittleEndian(number, _format.Length);
        part.Write(number);
        part.Write(_format);
        part.Write("data"u8);
        BinaryPrimitives.WriteInt32LittleEndian(number, size);
        part.Write(number);
        for (var i = first; i < end; i++)
        {
            part.Write(Content(i));
        }
    }
}

/// <summary>Frames that follow one another.</summary>
internal sealed class Mp3Track : SoundTrack
{
    public Mp3Track(FileWindow file) : base(file, "audio/mpeg")
    {
        double time = 0;
        for (var at = AudioLength.Mp3Start(file.At(0, (int)Math.Min(10, file.Length))); at + 4 <= file.Length;)
        {
            if (AudioLength.Mp3Frame(file.At(at, 4)) is not { } frame)
            {
                at++; // Between frames, or a tag at the end.
                continue;
            }

            var size = (int)Math.Min(frame.Size, file.Length - at);

            // The first frame may only tell the length of the whole file, which would be wrong for a part.
            if (Packets.Count > 0 || !IsTable(file.At(at, Math.Min(size, 64))))
            {
                Add(new SoundPacket(at, size, time));
            }

            time += frame.Seconds;
            at += frame.Size;
        }

        Seconds = Math.Max(Seconds, time);
    }

    private static bool IsTable(ReadOnlySpan<byte> frame) => frame.IndexOf("Xing"u8) >= 0 || frame.IndexOf("Info"u8) >= 0 || frame.IndexOf("VBRI"u8) >= 0;

    private protected override void Write(Stream part, int first, int end)
    {
        for (var i = first; i < end; i++)
        {
            part.Write(Content(i));
        }
    }
}

/// <summary>Opus or Vorbis, page by page. Every page has a number and a check sum, which are written anew.</summary>
internal sealed class OggTrack : SoundTrack
{
    private static readonly uint[] Table = CreateTable();

    private readonly List<(long Offset, int Size)> _head = [];

    public OggTrack(FileWindow file) : base(file, "audio/ogg")
    {
        var (rate, skipped, serial, missing, last) = (0d, 0L, 0u, 0, 0L);
        for (long at = 0; at + 27 <= file.Length && file.At(at, 4).SequenceEqual("OggS"u8);)
        {
            var page = file.At(at, 27);
            var position = BinaryPrimitives.ReadInt64LittleEndian(page[6..]);
            var stream = BinaryPrimitives.ReadUInt32LittleEndian(page[14..]);
            var segments = page[26];
            var (size, packets) = (27 + segments, 0);
            foreach (var segment in file.At(at + 27, segments))
            {
                size += segment;
                packets += segment < 255 ? 1 : 0;
            }

            if (rate is 0)
            {
                var head = file.At(at + 27 + segments, (int)Math.Min(19, file.Length - at - 27 - segments));
                (rate, skipped, missing) = head.StartsWith("OpusHead"u8) ? (48_000, BinaryPrimitives.ReadUInt16LittleEndian(head[10..]), 2)
                    : head[1..].StartsWith("vorbis"u8) ? (BinaryPrimitives.ReadUInt32LittleEndian(head[12..]), 0, 3)
                    : (0, 0, 0);
                serial = rate is 0 ? 0 : stream;
            }

            if (rate > 0 && stream == serial)
            {
                size = (int)Math.Min(size, file.Length - at);
                if (missing > 0)
                {
                    missing -= packets;
                    _head.Add((at, size));
                }
                else
                {
                    Add(new SoundPacket(at, size, Math.Max(0, last - skipped) / rate, position));
                    last = Math.Max(last, position); // -1: no packet ends on this page.
                }
            }

            at += size;
        }

        Seconds = rate > 0 ? Math.Max(Seconds, (last - skipped) / rate) : throw new InvalidDataException();
    }

    private protected override void Write(Stream part, int first, int end)
    {
        uint number = 0;
        foreach (var (offset, size) in _head)
        {
            WritePage(part, File.At(offset, size), 0, number++, last: false);
        }

        long before = 0;
        for (var i = first - 1; i >= 0 && before == 0; i--)
        {
            before = Math.Max(before, Packets[i].Mark);
        }

        for (var i = first; i < end; i++)
        {
            WritePage(part, Content(i), Packets[i].Mark < 0 ? -1 : Packets[i].Mark - before, number++, i == end - 1);
        }
    }

    private static void WritePage(Stream part, ReadOnlySpan<byte> page, long position, uint number, bool last)
    {
        var copy = page.ToArray();
        copy[5] = (byte)((copy[5] & ~4) | (last ? 4 : 0));
        BinaryPrimitives.WriteInt64LittleEndian(copy.AsSpan(6), position);
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(18), number);
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(22), 0);
        uint sum = 0;
        foreach (var next in copy)
        {
            sum = (sum << 8) ^ Table[(sum >> 24) ^ next];
        }

        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(22), sum);
        part.Write(copy);
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value << 1) ^ ((value & 0x8000_0000) != 0 ? 0x04C1_1DB7u : 0);
            }

            table[i] = value;
        }

        return table;
    }
}
