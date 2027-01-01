using System.Diagnostics;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Finding parts of the approved knowledge, and checking quotes and links (Phase 99).</summary>
public sealed class KnowledgeTextTests
{
    private static readonly Guid Organization = Guid.NewGuid();

    private static KnowledgeSource Source(string title, string text) => KnowledgeSource.Question(Guid.NewGuid(), Organization, title, text, Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    [Fact]
    public void Long_texts_are_split_between_lines_and_keep_their_heading()
    {
        Assert.Equal("Short.", Assert.Single(KnowledgeText.Split(Source("a", "Short."))).Text);

        var lines = Enumerable.Range(0, 100).Select(i => $"Line {i} about parcels.").ToList();
        var parts = KnowledgeText.Split(Source("a", "# Shipping\n" + string.Join('\n', lines))).ToList();
        Assert.True(parts.Count > 1);
        Assert.All(parts, p => Assert.StartsWith("# Shipping\n", p.Text, StringComparison.Ordinal));
        Assert.Equal(lines, parts.SelectMany(p => p.Text.Split('\n').Skip(1)));
        Assert.Equal(Enumerable.Range(0, parts.Count), parts.Select(p => p.Index));

        // One endless line, also of signs that take two places.
        var faces = string.Concat(Enumerable.Repeat("😀", 2000)) + "x";
        Assert.Equal(faces, string.Concat(KnowledgeText.Split(Source("a", faces)).Select(p => p.Text)));
        Assert.All(KnowledgeText.Split(Source("a", "x" + faces)), p => Assert.False(char.IsLowSurrogate(p.Text[0])));
    }

    [Fact]
    public void The_parts_that_fit_are_found_whatever_the_ending_or_accent()
    {
        var sources = new[]
        {
            Source("Opening hours", "We are open from 9 to 5."), Source("Devoluciones", "Puede devolver el artículo en 30 días."),
            Source("Price list", "A lamp costs 20 euros."), Source("送料について", "送料は無料です。"),
        };
        var passages = sources.SelectMany(KnowledgeText.Split).ToList();
        Assert.Equal(["Price list"], Find("prices lamps"));
        Assert.Equal(["Devoluciones"], Find("DEVOLUCION articulos"));
        Assert.Equal(["送料について"], Find("送料"));
        Assert.Empty(Find("weather"));
        Assert.Equal(["Opening hours"], Find("weather", sources[0].Id));
        Assert.Equal(["Opening hours", "Price list"], Find("open lamp"));

        // Only as much as fits: the best first.
        var crowd = Enumerable.Range(0, 50).Select(i => Source($"Note {i}", "delivery " + new string('a', 900))).Append(Source("Islands", "delivery to islands")).SelectMany(KnowledgeText.Split).ToList();
        var some = KnowledgeText.Select(crowd, "delivery islands", new HashSet<Guid>(), 3000);
        Assert.Equal(4, some.Count);
        Assert.Equal("Islands", some[^1].Source.Title);

        List<string> Find(string words, params Guid[] chosen) => KnowledgeText.Select(passages, words, chosen.ToHashSet(), 10_000).Select(p => p.Source.Title).ToList();
    }

    [Theory]
    [InlineData("send it back within 30 days", true)]
    [InlineData("Send it back,  within “30” days", true)]
    [InlineData("Send it back … unused", true)]
    [InlineData("Send it back within 60 days", false)]
    [InlineData("end it back within 30 days", false)]
    [InlineData("days", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_quote_has_to_be_in_the_text(string? quote, bool found) =>
        Assert.Equal(found, KnowledgeText.Quotes("Returns\n\nSend it back within **30** days.\n- It is unused.", quote));

    [Fact]
    public void A_very_short_text_can_be_quoted_as_a_whole()
    {
        Assert.True(KnowledgeText.Quotes("Yes.", "yes"));
        Assert.False(KnowledgeText.Quotes("Yes.", "no"));
        Assert.False(KnowledgeText.Quotes("!", ""));
    }

    [Fact]
    public void Links_that_nobody_approved_are_noticed()
    {
        string[] known = ["See https://shop.example.org/returns?a=1 for more.", "https://help.example.org/"];
        Assert.False(KnowledgeText.HasUnknownLink("No link at all.", known));
        Assert.False(KnowledgeText.HasUnknownLink("Look here: https://shop.example.org/returns?a=1.", known));
        Assert.True(KnowledgeText.HasUnknownLink("Look here: https://shop.example.org/refunds", known));
        Assert.True(KnowledgeText.HasUnknownLink("Look at www.example.com!", known));
    }

    [Fact]
    public void A_large_knowledge_is_searched_quickly()
    {
        var text = string.Join('\n', Enumerable.Range(0, 1400).Select(i => $"Paragraph {i} tells something about parcels, prices and días festivos."))[..90_000];
        var sources = Enumerable.Range(0, 200).Select(i => Source($"Title {i}", text)).ToList();
        var clock = Stopwatch.StartNew();
        Assert.NotEmpty(KnowledgeText.Select(sources.SelectMany(KnowledgeText.Split).ToList(), "parcels festivo price", new HashSet<Guid>(), 60_000));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"{clock.Elapsed}");
        TestContext.Current.TestOutputHelper?.WriteLine($"{clock.Elapsed}");
    }
}
