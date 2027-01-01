using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Application.Ai;

/// <param name="Index">Which part of its source it is, from 0.</param>
public sealed record KnowledgePassage(KnowledgeSource Source, int Index, string Text);

/// <summary>
/// Finds the parts of the approved knowledge that fit a question, and checks what an answer claims to quote (Phase 99, ADR-090).
/// Everything is done in memory for one answer: there is no index that could still contain what was withdrawn.
/// </summary>
public static partial class KnowledgeText
{
    private const int PassageLength = 1500;
    private const int MinQuoteLength = 8;
    private const int StemLength = 6;

    /// <summary>Parts that end with a line where possible. Later parts begin with the heading they belong to.</summary>
    public static IEnumerable<KnowledgePassage> Split(KnowledgeSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var part = new StringBuilder();
        var (index, heading) = (0, string.Empty);
        foreach (var line in source.Text.Split('\n').SelectMany(Cut))
        {
            if (part.Length > 0 && part.Length + line.Length > PassageLength)
            {
                yield return new(source, index++, part.ToString().Trim());
                part.Clear().Append(heading);
            }

            if (line.StartsWith('#') && line.Length <= 200)
            {
                heading = line + "\n";
            }

            part.Append(line).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(part.ToString()))
        {
            yield return new(source, index, part.ToString().Trim());
        }
    }

    /// <summary>The best parts that fit, in the order of their sources.</summary>
    /// <param name="words">What to look for, in any order.</param>
    /// <param name="chosen">Sources that look right by their title.</param>
    public static IReadOnlyList<KnowledgePassage> Select(IReadOnlyList<KnowledgePassage> passages, string words, IReadOnlySet<Guid> chosen, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(passages);
        ArgumentNullException.ThrowIfNull(chosen);
        var wanted = Stems(words).Distinct(StringComparer.Ordinal).Select((stem, i) => (stem, i)).ToDictionary(w => w.stem, w => w.i, StringComparer.Ordinal);
        var counts = new int[passages.Count][];
        var lengths = new int[passages.Count];
        var with = new int[wanted.Count];
        for (var p = 0; p < passages.Count; p++)
        {
            counts[p] = new int[wanted.Count];
            foreach (var stem in Stems(passages[p].Source.Title + "\n" + passages[p].Text))
            {
                lengths[p]++;
                if (wanted.TryGetValue(stem, out var w) && counts[p][w]++ == 0)
                {
                    with[w]++;
                }
            }
        }

        // BM25: rare words say more than common ones, and a long part is not better for being long.
        var average = Math.Max(1, lengths.DefaultIfEmpty(1).Average());
        var ranked = Enumerable.Range(0, passages.Count).Select(p => (Index: p, Score: (chosen.Contains(passages[p].Source.Id) ? 1 : 0) + Enumerable.Range(0, wanted.Count).Sum(w =>
                counts[p][w] == 0 ? 0 : Math.Log(1 + ((passages.Count - with[w] + 0.5) / (with[w] + 0.5))) * counts[p][w] * 2.2 / (counts[p][w] + 1.2 * (0.25 + (0.75 * lengths[p] / average))))))
            .Where(r => r.Score > 0).OrderByDescending(r => r.Score).ThenBy(r => r.Index);
        var (taken, length) = (new List<int>(), 0);
        foreach (var (index, _) in ranked)
        {
            if ((length += passages[index].Text.Length) > maxLength)
            {
                break;
            }

            taken.Add(index);
        }

        return taken.Order().Select(i => passages[i]).ToList();
    }

    /// <summary>Whether a quote is in the text word for word. Spaces, punctuation and capitals do not count, and "…" may leave something out.</summary>
    public static bool Quotes(string text, string? quote)
    {
        var where = Plain(text);
        var parts = Ellipsis().Split(quote ?? string.Empty).Select(Plain).Where(p => p.Trim().Length > 0).ToList();
        return parts.Sum(p => p.Trim().Length) >= Math.Min(MinQuoteLength, Math.Max(1, where.Trim().Length)) && parts.All(p => where.Contains(p, StringComparison.Ordinal));
    }

    /// <summary>A link that is in none of the texts was made up.</summary>
    public static bool HasUnknownLink(string answer, IReadOnlyCollection<string> known) =>
        Link().Matches(answer).Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'', '»', '”')).Any(link => !known.Any(k => k.Contains(link, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Beginnings of words without accents, so that "prices" finds "price". Languages without spaces give pairs of letters.</summary>
    private static IEnumerable<string> Stems(string text)
    {
        foreach (var word in Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff'))
            {
                for (var i = 0; i < Math.Max(1, word.Length - 1); i++)
                {
                    yield return word.Substring(i, Math.Min(2, word.Length));
                }

                continue;
            }

            var stem = word.Length > 3 && word[^1] == 's' ? word[..^1] : word;
            yield return stem.Length > StemLength ? stem[..StemLength] : stem;
        }
    }

    /// <summary>Words in small letters without accents, each between single spaces.</summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length + 2).Append(' ');
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c))
            {
                plain.Append(char.ToLowerInvariant(c));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && plain[^1] != ' ')
            {
                plain.Append(' ');
            }
        }

        return plain[^1] == ' ' ? plain.ToString() : plain.Append(' ').ToString();
    }

    private static IEnumerable<string> Cut(string line)
    {
        while (line.Length > PassageLength)
        {
            var end = line.LastIndexOf(' ', PassageLength - 1, PassageLength / 2);
            end = end > 0 ? end + 1 : char.IsHighSurrogate(line[PassageLength - 1]) ? PassageLength - 1 : PassageLength;
            yield return line[..end];
            line = line[end..];
        }

        yield return line;
    }

    [GeneratedRegex(@"\.{3,}|…", RegexOptions.CultureInvariant)]
    private static partial Regex Ellipsis();

    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}
