using Audorix.Ruentis.Application.Ai;
using Xunit;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 93: recordings and videos are cut into parts that providers can read, with nothing lost.</summary>
public sealed class SoundTrackTests
{
    private static byte[] Read(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Recordings", name));

    [Theory]
    [InlineData("tone.mp3", "audio/mpeg", "audio/mpeg")]
    [InlineData("opus.ogg", "audio/ogg", "audio/ogg")]
    [InlineData("vorbis.ogg", "audio/ogg", "audio/ogg")]
    [InlineData("speaking.webm", "video/webm", "audio/webm")]
    [InlineData("speaking.mp4", "video/mp4", "audio/mp4")]
    [InlineData("phone.mov", "video/quicktime", "audio/mp4")]
    [InlineData("fragments.m4a", "audio/mp4", "audio/mp4")]
    public void Parts_are_files_of_their_own_and_together_the_whole(string name, string type, string partType)
    {
        var file = Read(name);
        var track = SoundTrack.Open(new MemoryStream(file), type)!;
        Assert.InRange(track.Seconds, 7.9, 8.2);
        var parts = Cut(track, 2.5);
        Assert.InRange(parts.Count, 3, 5);
        Assert.InRange(parts[0].Start, 0, 0.05); // A first frame may only describe the file.
        Assert.Equal(track.Seconds, parts[^1].End, 3);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            Assert.Equal(partType, part.ContentType);
            Assert.True(i == 0 || part.Start == parts[i - 1].End);
            Assert.True(part.Content.Length < file.Length);

            // Read again, as a provider does: by another reader, and by this one.
            Assert.InRange(AudioLength.Measure(part.Content, partType)!.Value, part.End - part.Start - 0.15, part.End - part.Start + 0.15);
            var again = SoundTrack.Open(new MemoryStream(part.Content), partType)!;
            Assert.InRange(again.Seconds, part.End - part.Start - 0.15, part.End - part.Start + 0.15);
        }
    }

    [Theory]
    [InlineData("speaking.webm", "video/webm")]
    [InlineData("speaking.mp4", "video/mp4")]
    [InlineData("phone.mov", "video/quicktime")]
    public void Cuts_are_made_in_pauses(string name, string type)
    {
        // There is one at the beginning of every second second, for 0.3 seconds.
        foreach (var part in Cut(SoundTrack.Open(new MemoryStream(Read(name)), type)!, 2.5).SkipLast(1))
        {
            Assert.InRange(part.End % 2, 0, 0.33);
        }
    }

    [Fact]
    public void Wave_files_are_cut_in_pauses_and_left_open_lengths_do_not_matter()
    {
        var second = AudioLength.Silence()[44..];
        for (var i = 0; i < second.Length; i++)
        {
            second[i] = (byte)(i * 37);
        }

        byte[] file = [.. AudioLength.Silence()[..44], .. second, .. second, .. second[..16_000], .. new byte[6400], .. second, .. second];
        file.AsSpan(40, 4).Fill(255);
        var parts = Cut(SoundTrack.Open(new MemoryStream(file), "audio/wav")!, 3);
        Assert.Equal(2, parts.Count);
        Assert.InRange(parts[0].End, 2.5, 2.7);
        Assert.Equal(file[44..], parts.SelectMany(p => p.Content[44..]).ToArray());
    }

    [Fact]
    public void Videos_without_sound_and_damaged_files_are_recognized()
    {
        Assert.Null(SoundTrack.Open(new MemoryStream(Read("mute.mp4")), "video/mp4"));
        Assert.Null(SoundTrack.Open(new MemoryStream(Read("mute.webm")), "video/webm"));
        foreach (var type in new[] { "audio/wav", "audio/mpeg", "audio/ogg", "audio/webm", "audio/mp4", "text/plain" })
        {
            Assert.Throws<InvalidDataException>(() => SoundTrack.Open(new MemoryStream(new byte[500]), type));
        }

        // Whatever is wrong with a file, it is never another error, and never endless work.
        var random = new Random(93);
        foreach (var (name, type) in new[] { ("tone.mp3", "audio/mpeg"), ("opus.ogg", "audio/ogg"), ("speaking.webm", "video/webm"), ("speaking.mp4", "video/mp4"), ("phone.mov", "video/quicktime"), ("fragments.m4a", "audio/mp4") })
        {
            var whole = Read(name);
            for (var i = 0; i < 200; i++)
            {
                var file = whole[..(i % 3 == 0 ? random.Next(1, whole.Length) : whole.Length)];
                for (var change = i % 20; change > 0; change--)
                {
                    file[random.Next(change % 2 == 0 ? Math.Min(600, file.Length) : file.Length)] = (byte)random.Next(256);
                }

                try
                {
                    if (SoundTrack.Open(new MemoryStream(file), type) is { } track)
                    {
                        var parts = Cut(track, Math.Max(2.5, track.Seconds / 50));
                        Assert.InRange(parts.Count, 1, 500);
                        Assert.InRange(parts.Sum(p => (long)p.Content.Length), 1, 20L * whole.Length);
                    }
                }
                catch (InvalidDataException)
                {
                    // Said as it should be.
                }
            }
        }
    }

    private static List<SoundPart> Cut(SoundTrack track, double length)
    {
        var parts = new List<SoundPart>();
        while (track.Cut(parts.Count == 0 ? 0 : parts[^1].End, length) is { } part)
        {
            parts.Add(part);
        }

        return parts;
    }
}
