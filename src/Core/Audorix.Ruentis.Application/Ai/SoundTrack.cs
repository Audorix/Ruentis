namespace Audorix.Ruentis.Application.Ai;

/// <param name="Start">In seconds from the beginning of the recording, as a player shows it.</param>
public sealed record SoundPart(byte[] Content, string ContentType, double Start, double End);

/// <summary>A piece of sound that cannot be divided, and where it is in the file.</summary>
/// <param name="Mark">What the format needs to write it again.</param>
internal readonly record struct SoundPacket(long Offset, int Size, double Start, long Mark = 0);

/// <summary>
/// The sound of a recording or a video (Phase 93), in parts that are files of their own. Nothing is
/// decoded: the packets are copied as they are, so it costs no quality and little time, and servers
/// need no other program for it. Providers take 25 MB at most, and few say when something was said.
/// </summary>
public abstract class SoundTrack
{
    /// <summary>A little below what providers take.</summary>
    public const int MaxPartBytes = 24 * 1024 * 1024;

    /// <summary>More than four hours have in any usual format. A file made to do harm could name billions.</summary>
    private const int MaxPackets = 2_000_000;

    private long _bytes;
    private int _named;

    private protected SoundTrack(FileWindow file, string contentType) => (File, ContentType) = (file, contentType);

    private protected FileWindow File { get; }

    public string ContentType { get; }

    public double Seconds { get; private protected set; }

    private protected List<SoundPacket> Packets { get; } = [];

    /// <summary>Null when there is no sound in it.</summary>
    /// <param name="file">Must be seekable, and stay open.</param>
    /// <exception cref="InvalidDataException">Damaged, or sound of a kind that is not known here.</exception>
    public static SoundTrack? Open(Stream file, string contentType)
    {
        ArgumentNullException.ThrowIfNull(file);
        var window = new FileWindow(file);
        try
        {
            SoundTrack? track = contentType switch
            {
                "audio/wav" => new WavTrack(window),
                "audio/mpeg" => new Mp3Track(window),
                "audio/ogg" => new OggTrack(window),
                "audio/webm" or "video/webm" => WebMTrack.Find(window),
                "audio/mp4" or "video/mp4" or "video/quicktime" => Mp4Track.Find(window),
                _ => throw new InvalidDataException(),
            };
            return track is null ? null : track.Packets.Count > 0 && track.Seconds is > 0 and < 1_000_000 ? track : throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("The recording is damaged.", ex);
        }
    }

    /// <summary>
    /// The part that begins at <paramref name="from"/>. It ends where it is quiet, shortly before the
    /// wanted length, so that few words are cut in two.
    /// </summary>
    /// <returns>Null at the end.</returns>
    public SoundPart? Cut(double from, double length)
    {
        var first = FirstAt(from);
        if (first == Packets.Count)
        {
            return null;
        }

        var (end, bytes) = (first, 0L);
        while (end < Packets.Count && (end == first || (Packets[end].Start < from + length && bytes + Packets[end].Size <= MaxPartBytes)))
        {
            bytes += Packets[end++].Size;
        }

        // A short rest is not worth a part of its own.
        if (end < Packets.Count && Seconds - Packets[end].Start < length / 4)
        {
            var rest = end;
            while (rest < Packets.Count && bytes + Packets[rest].Size <= MaxPartBytes)
            {
                bytes += Packets[rest++].Size;
            }

            end = rest == Packets.Count ? rest : end;
        }

        if (end < Packets.Count)
        {
            end = QuietestBetween(Math.Max(first + 1, FirstAt(from + (length * 0.75))), end);
        }

        using var part = new MemoryStream();
        Write(part, first, end);
        return new SoundPart(part.ToArray(), ContentType, Packets[first].Start, EndOf(end - 1));
    }

    private protected void Add(SoundPacket packet)
    {
        CountPacket();
        _bytes += packet.Size;
        if (_bytes > File.Length)
        {
            throw new InvalidDataException(); // The same bytes again and again.
        }

        // Time always goes on, so that a part never begins where the last one did.
        Packets.Add(Packets.Count > 0 && packet.Start < Packets[^1].Start + 0.001 ? packet with { Start = Packets[^1].Start + 0.001 } : packet);
        Seconds = Math.Max(Seconds, Packets[^1].Start + 0.001);
    }

    /// <summary>Also for what the file names but does not have.</summary>
    private protected void CountPacket()
    {
        if (++_named > MaxPackets)
        {
            throw new InvalidDataException();
        }
    }

    private protected double EndOf(int packet) => packet + 1 < Packets.Count ? Packets[packet + 1].Start : Seconds;

    private protected ReadOnlySpan<byte> Content(int packet) => File.At(Packets[packet].Offset, Packets[packet].Size);

    /// <summary>A playable file of the packets before <paramref name="end"/>.</summary>
    private protected abstract void Write(Stream part, int first, int end);

    /// <summary>Compressed sound needs fewer bytes where it is quiet.</summary>
    private protected virtual double Loudness(int packet) => Packets[packet].Size / Math.Max(0.001, EndOf(packet) - Packets[packet].Start);

    private int FirstAt(double seconds)
    {
        var (low, high) = (0, Packets.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = Packets[middle].Start < seconds - 0.0005 ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    /// <summary>The middle of the quietest quarter of a second. Without a difference, the last one.</summary>
    private int QuietestBetween(int start, int end)
    {
        if (start >= end)
        {
            return end;
        }

        var width = Math.Clamp((int)Math.Round(0.25 * (end - start) / Math.Max(0.001, EndOf(end - 1) - Packets[start].Start)), 1, end - start);
        var levels = new double[end - start];
        for (var i = 0; i < levels.Length; i++)
        {
            levels[i] = Loudness(start + i);
        }

        var (sum, best, at) = (levels.AsSpan(0, width).ToArray().Sum(), double.MaxValue, end);
        for (var i = 0; ; i++)
        {
            if (sum <= best * 1.0001)
            {
                (best, at) = (Math.Min(best, sum), start + i + ((width + 1) / 2));
            }

            if (i + width >= levels.Length)
            {
                return at;
            }

            sum += levels[i + width] - levels[i];
        }
    }
}

/// <summary>Reads a file in pieces: a video can be far larger than the memory.</summary>
internal sealed class FileWindow(Stream file)
{
    private byte[] _buffer = new byte[128 * 1024];
    private long _start;
    private int _filled;

    public long Length { get; } = file.Length;

    /// <summary>Valid until the next call.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Behind the end of the file.</exception>
    public ReadOnlySpan<byte> At(long offset, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Length - offset);
        if (offset < _start || offset + count > _start + _filled)
        {
            if (count > _buffer.Length)
            {
                _buffer = new byte[count];
            }

            file.Position = offset;
            _start = offset;
            _filled = file.ReadAtLeast(_buffer, (int)Math.Min(_buffer.Length, Length - offset), throwOnEndOfStream: false);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _filled);
        }

        return _buffer.AsSpan((int)(offset - _start), count);
    }
}
