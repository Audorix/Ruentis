using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Attachments;

namespace Audorix.Ruentis.Application.Search;

/// <summary>A place in an approved transcript where words of a search were said (Phase 94).</summary>
/// <param name="Start">In seconds from the beginning of the recording; null for voice notes, which have no times.</param>
public sealed record SpokenMatch(Guid AttachmentId, double? Start, string Text)
{
    private const int PerRecording = 2;
    private const int MaxLength = 200;

    /// <summary>The places with the most of the words, in the order they were said.</summary>
    internal static IEnumerable<SpokenMatch> Find(AttachmentTranscript transcript, IReadOnlyList<string> terms)
    {
        var lines = RecordingService.ReadLines(transcript.Lines)?.Select(l => ((double?)l.Start, l.Text)) ?? [(null, transcript.Text)];
        return lines
            .Select((line, index) => (Index: index, Start: line.Item1, line.Text, Found: Count(line.Text, terms)))
            .Where(l => l.Found > 0)
            .OrderByDescending(l => l.Found).ThenBy(l => l.Index).Take(PerRecording).OrderBy(l => l.Index)
            .Select(l => new SpokenMatch(transcript.AttachmentId, l.Start, Excerpt(l.Text, terms)));
    }

    private static int Count(string text, IReadOnlyList<string> terms)
    {
        var words = SearchText.Normalize(text).Split(' ');
        return terms.Count(t => words.Any(w => w.StartsWith(t, StringComparison.Ordinal)));
    }

    /// <summary>A long text from a few words before the first one that was found.</summary>
    private static string Excerpt(string text, IReadOnlyList<string> terms)
    {
        if (text.Length <= MaxLength)
        {
            return text;
        }

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var from = Math.Max(0, Array.FindIndex(words, w => Count(w, terms) > 0) - 6);
        var (to, length) = (from, 0);
        while (to < words.Length && (to == from || length + words[to].Length < MaxLength))
        {
            length += words[to++].Length + 1;
        }

        var piece = string.Join(' ', words[from..to]);
        return $"{(from > 0 ? "…" : string.Empty)}{(piece.Length > 2 * MaxLength ? piece[..(2 * MaxLength)] : piece)}{(to < words.Length ? "…" : string.Empty)}";
    }
}
