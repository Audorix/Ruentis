using System.Buffers.Binary;
using System.Text;

namespace Audorix.Ruentis.Application.Ai;

/// <summary>
/// The first sound track of an MP4 or QuickTime file, also of a video, and also when it was written
/// in fragments while recording. A part is an M4A file.
/// </summary>
internal sealed class Mp4Track : SoundTrack
{
    private const int MaxTableBytes = 64 * 1024 * 1024;

    private byte[] _entry = [];
    private uint _id;
    private uint _scale;

    private Mp4Track(FileWindow file) : base(file, "audio/mp4")
    {
    }

    private readonly record struct Box(string Name, int Start, int End);

    public static Mp4Track? Find(FileWindow file)
    {
        var track = new Mp4Track(file);
        uint usualTime = 0, usualSize = 0;
        long time = 0;
        var (seen, found) = (false, false);
        for (long at = 0; at + 8 <= file.Length;)
        {
            var head = file.At(at, (int)Math.Min(16, file.Length - at));
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var name = Encoding.ASCII.GetString(head.Slice(4, 4));
            size = size switch { 1 => BinaryPrimitives.ReadInt64BigEndian(head[8..]), 0 => file.Length - at, _ => size };
            if (size < 8)
            {
                break;
            }

            if (name is "moov" or "moof" && size <= Math.Min(MaxTableBytes, file.Length - at))
            {
                var content = file.At(at, (int)size).ToArray();
                var inside = Boxes(content, 8, content.Length);
                if (name == "moov")
                {
                    seen = true;
                    found = track.ReadMovie(content, inside, ref usualTime, ref usualSize);
                }
                else if (found)
                {
                    foreach (var part in inside.Where(b => b.Name == "traf"))
                    {
                        track.ReadFragment(content, part, at, usualTime, usualSize, ref time);
                    }
                }
            }

            at += size;
        }

        return found ? track : seen ? null : throw new InvalidDataException();
    }

    private static List<Box> Boxes(byte[] file, int start, int end)
    {
        var boxes = new List<Box>();
        for (var at = start; at + 8 <= end;)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
            var next = size == 0 ? end : at + (long)size;
            if (next < at + 8 || next > end)
            {
                break;
            }

            boxes.Add(new Box(Encoding.ASCII.GetString(file, at + 4, 4), at + 8, (int)next));
            at = (int)next;
        }

        return boxes;
    }

    private static Box? Inside(byte[] file, Box box, params ReadOnlySpan<string> path)
    {
        Box? found = box;
        foreach (var name in path)
        {
            found = Boxes(file, found.Value.Start, found.Value.End).Where(b => b.Name == name).Select(b => (Box?)b).FirstOrDefault();
            if (found is null)
            {
                return null;
            }
        }

        return found;
    }

    private static uint Number(byte[] file, int at) => BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));

    /// <summary>False when there is no sound track.</summary>
    /// <exception cref="InvalidDataException">None of a kind that is known here.</exception>
    private bool ReadMovie(byte[] file, List<Box> movie, ref uint usualTime, ref uint usualSize)
    {
        var unknown = false;
        foreach (var track in movie.Where(b => b.Name == "trak"))
        {
            if (Inside(file, track, "mdia", "hdlr") is not { } handler || Encoding.ASCII.GetString(file, handler.Start + 8, 4) != "soun"
                || Inside(file, track, "mdia", "minf", "stbl") is not { } tables || Inside(file, track, "mdia", "mdhd") is not { } media
                || Inside(file, track, "tkhd") is not { } header || Inside(file, tables, "stsd") is not { } kinds)
            {
                continue;
            }

            _scale = Number(file, media.Start + (file[media.Start] == 1 ? 20 : 12));
            _id = Number(file, header.Start + (file[header.Start] == 1 ? 20 : 12));
            if (_scale == 0 || Describe(file, kinds) is not { } entry)
            {
                unknown = true; // Phones add a second track that others can read.
                continue;
            }

            _entry = entry;

            ReadTables(file, tables);
            var id = _id;
            foreach (var usual in movie.Where(b => b.Name == "mvex").SelectMany(b => Boxes(file, b.Start, b.End)).Where(b => b.Name == "trex" && Number(file, b.Start + 4) == id))
            {
                (usualTime, usualSize) = (Number(file, usual.Start + 12), Number(file, usual.Start + 16));
            }

            return true;
        }

        return unknown ? throw new InvalidDataException() : false;
    }

    /// <summary>What decoders need to know about the sound. QuickTime writes it in a way of its own, which few others read.</summary>
    private static byte[]? Describe(byte[] file, Box kinds)
    {
        if (Boxes(file, kinds.Start + 8, kinds.End) is not [var entry, ..] || entry.Name is not ("mp4a" or "Opus" or "alac" or "fLaC" or ".mp3"))
        {
            return null;
        }

        var version = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(entry.Start + 8));
        if (version == 0)
        {
            return file[(entry.Start - 8)..entry.End];
        }

        var more = Boxes(file, entry.Start + 28 + (version == 1 ? 16 : 36), entry.End);
        if (more.Where(b => b.Name == "wave").Select(b => (Box?)b).FirstOrDefault() is { } wave)
        {
            more = Boxes(file, wave.Start, wave.End);
        }

        if (more.Where(b => b.Name == "esds").Select(b => file[(b.Start - 8)..b.End]).FirstOrDefault() is not { } codec)
        {
            return null;
        }

        byte[] plain = [.. file.AsSpan(entry.Start - 8, 36), .. codec];
        BinaryPrimitives.WriteInt32BigEndian(plain, plain.Length);
        BinaryPrimitives.WriteUInt16BigEndian(plain.AsSpan(16), 0);
        plain.AsSpan(18, 6).Clear();
        if (version == 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(plain.AsSpan(24), 2); // The real numbers are in the description of the codec.
            BinaryPrimitives.WriteUInt32BigEndian(plain.AsSpan(32), 48_000u << 16);
        }

        plain.AsSpan(28, 4).Clear();
        return plain;
    }

    private void ReadTables(byte[] file, Box tables)
    {
        var inside = Boxes(file, tables.Start, tables.End);
        Box? Table(string name) => inside.Where(b => b.Name == name).Select(b => (Box?)b).FirstOrDefault();
        if (Table("stsz") is not { } sizes || Table("stsc") is not { } groups || (Table("stco") ?? Table("co64")) is not { } places || Table("stts") is not { } times)
        {
            return; // In fragments.
        }

        var (usual, count, wide) = (Number(file, sizes.Start + 4), Number(file, sizes.Start + 8), places.Name == "co64");
        var (chunks, groupCount, timeCount) = (Number(file, places.Start + 4), Number(file, groups.Start + 4), Number(file, times.Start + 4));
        long time = 0;
        uint sample = 0, timesLeft = 0, duration = 0;
        var (group, nextTime) = (0, 0);
        for (uint chunk = 1; chunk <= chunks && sample < count; chunk++)
        {
            while (group + 1 < groupCount && Number(file, groups.Start + 8 + ((group + 1) * 12)) <= chunk)
            {
                group++;
            }

            var offset = wide ? BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(checked((int)(places.Start + 8 + ((chunk - 1) * 8))))) : Number(file, checked((int)(places.Start + 8 + ((chunk - 1) * 4))));
            for (var left = Number(file, groups.Start + 8 + (group * 12) + 4); left > 0 && sample < count; left--, sample++)
            {
                while (timesLeft == 0 && nextTime < timeCount)
                {
                    (timesLeft, duration) = (Number(file, times.Start + 8 + (nextTime * 8)), Number(file, times.Start + 12 + (nextTime * 8)));
                    nextTime++;
                }

                timesLeft -= timesLeft > 0 ? 1u : 0;
                var size = usual > 0 ? usual : Number(file, checked((int)(sizes.Start + 12 + (sample * 4))));
                AddSample(offset, size, duration, ref time);
                offset += size;
            }
        }
    }

    private void ReadFragment(byte[] file, Box fragment, long place, uint usualTime, uint usualSize, ref long time)
    {
        var inside = Boxes(file, fragment.Start, fragment.End);
        if (inside.Where(b => b.Name == "tfhd").Select(b => (Box?)b).FirstOrDefault() is not { } head || Number(file, head.Start + 4) != _id)
        {
            return;
        }

        var (flags, at) = (Number(file, head.Start) & 0xFFFFFF, head.Start + 8);
        long Next(uint flag, int bytes, long otherwise)
        {
            if ((flags & flag) == 0)
            {
                return otherwise;
            }

            at += bytes;
            return bytes == 8 ? BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(at - 8)) : Number(file, at - 4);
        }

        var start = Next(0x1, 8, place);
        Next(0x2, 4, 0);
        (usualTime, usualSize) = ((uint)Next(0x8, 4, usualTime), (uint)Next(0x10, 4, usualSize));
        var offset = start;
        foreach (var box in inside)
        {
            if (box.Name == "tfdt")
            {
                time = file[box.Start] == 1 ? BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(box.Start + 4)) : Number(file, box.Start + 4);
            }
            else if (box.Name == "trun")
            {
                var (has, count, row) = (Number(file, box.Start) & 0xFFFFFF, Number(file, box.Start + 4), box.Start + 8);
                if ((has & 0x1) != 0)
                {
                    offset = start + BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(row));
                    row += 4;
                }

                row += (has & 0x4) != 0 ? 4 : 0;
                for (uint i = 0; i < count; i++)
                {
                    var (duration, size) = (usualTime, usualSize);
                    if ((has & 0x100) != 0)
                    {
                        duration = Number(file, row);
                        row += 4;
                    }

                    if ((has & 0x200) != 0)
                    {
                        size = Number(file, row);
                        row += 4;
                    }

                    row += ((has & 0x400) != 0 ? 4 : 0) + ((has & 0x800) != 0 ? 4 : 0);
                    AddSample(offset, size, duration, ref time);
                    offset += size;
                }
            }
        }
    }

    private void AddSample(long offset, uint size, uint duration, ref long time)
    {
        // A file that was cut off names sound it does not have.
        if (offset >= 0 && size <= MaxPartBytes && offset + size <= File.Length)
        {
            Add(new SoundPacket(offset, (int)size, time / (double)_scale, duration));
            Seconds = Math.Max(Seconds, (time + duration) / (double)_scale);
        }
        else
        {
            CountPacket();
        }

        time += duration;
    }

    private protected override void Write(Stream part, int first, int end)
    {
        long duration = 0, bytes = 0;
        var (sizes, times) = (new List<uint>(), new List<(uint Count, uint Time)>());
        for (var i = first; i < end; i++)
        {
            var time = (uint)Packets[i].Mark;
            sizes.Add((uint)Packets[i].Size);
            bytes += Packets[i].Size;
            duration += time;
            if (times.Count > 0 && times[^1].Time == time)
            {
                times[^1] = (times[^1].Count + 1, time);
            }
            else
            {
                times.Add((1, time));
            }
        }

        var kind = Pack("ftyp", "M4A "u8.ToArray(), Numbers(0x200), "M4A mp42isom"u8.ToArray());

        // The table names the place of the sound behind it, so it is written twice: its length stays the same.
        var movie = Movie(0);
        movie = Movie((uint)(kind.Length + movie.Length + 8));
        part.Write(kind);
        part.Write(movie);
        part.Write(Numbers((uint)(bytes + 8)));
        part.Write("mdat"u8);
        for (var i = first; i < end; i++)
        {
            part.Write(Content(i));
        }

        byte[] Movie(uint place)
        {
            var length = (uint)Math.Min(uint.MaxValue, duration);
            byte[] still = Numbers(0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000);
            return Pack("moov",
                Pack("mvhd", Numbers(0, 0, 0, _scale, length, 0x10000, 0x01000000, 0, 0), still, Numbers(0, 0, 0, 0, 0, 0, 2)),
                Pack("trak",
                    Pack("tkhd", Numbers(7, 0, 0, 1, 0, length, 0, 0, 0, 0x01000000), still, Numbers(0, 0)),
                    Pack("mdia",
                        Pack("mdhd", Numbers(0, 0, 0, _scale, length, 0x55C40000)),
                        Pack("hdlr", Numbers(0, 0), "soun"u8.ToArray(), Numbers(0, 0, 0), [0]),
                        Pack("minf",
                            Pack("smhd", Numbers(0, 0)),
                            Pack("dinf", Pack("dref", Numbers(0, 1), Pack("url ", Numbers(1)))),
                            Pack("stbl",
                                Pack("stsd", Numbers(0, 1), _entry),
                                Pack("stts", Numbers([0, (uint)times.Count, .. times.SelectMany(t => new[] { t.Count, t.Time })])),
                                Pack("stsc", Numbers(0, 1, 1, (uint)sizes.Count, 1)),
                                Pack("stsz", Numbers([0, 0, (uint)sizes.Count, .. sizes])),
                                Pack("stco", Numbers(0, 1, place)))))));
        }
    }

    private static byte[] Numbers(params ReadOnlySpan<uint> values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }

    private static byte[] Pack(string name, params ReadOnlySpan<byte[]> content)
    {
        var length = 8;
        foreach (var next in content)
        {
            length += next.Length;
        }

        var box = new byte[length];
        BinaryPrimitives.WriteInt32BigEndian(box, length);
        Encoding.ASCII.GetBytes(name, box.AsSpan(4));
        var at = 8;
        foreach (var next in content)
        {
            next.CopyTo(box, at);
            at += next.Length;
        }

        return box;
    }
}
