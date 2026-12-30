using System.IO.Compression;
using System.Text.Json;
using Audorix.Ruentis.Application.Importing;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 168: reading what our script for Microsoft Teams wrote.</summary>
public sealed class TeamsImportTests
{
    private const string Index = """
        {"format":"ruentis-teams","version":1,
         "people":[{"id":"u1","name":"Ana","email":"ana@example.com"},{"id":"u2","name":"Ben","email":null}],
         "teams":[
          {"id":"t1","name":"Sales","visibility":"public","archived":false,"channels":[
            {"id":"19:a@thread.tacv2","name":"General","type":"standard","folder":"aa","failed":false,"created":"2020-01-01T10:00:00Z","members":["u1","u2"]},
            {"id":"19:b@thread.tacv2","name":"Deals","type":"private","folder":"bb","failed":false,"members":["u1"]},
            {"id":"19:c@thread.tacv2","name":"Locked","type":"shared","folder":"cc","failed":true,"members":[]}]},
          {"id":"t2","name":"A team whose name is so long that together with its channel it does not fit anywhere","visibility":null,"channels":[
            {"id":"19:d@thread.tacv2","name":"General","type":"standard","folder":"dd","failed":false,"members":[]}]}]}
        """;

    [Theory]
    [InlineData("<p>Hello <strong>big </strong>world</p><p>&nbsp;</p><p>Next &amp; last</p>", "Hello **big** world\n\nNext & last")]
    [InlineData("<div>a<br>b</div>", "a\nb")]
    [InlineData("<ul><li>one</li><li><em>two</em></li></ul><ol><li>x</li><li>y</li></ol>", "- one\n- _two_\n1. x\n2. y")]
    [InlineData("<a href=\"https://example.com/a(b)\">here</a> <a href=\"javascript:alert(1)\">bad</a>", "[here](https://example.com/a%28b%29) bad")]
    [InlineData("<a href=\"https://example.com/\">https://example.com/</a>", "https://example.com/")]
    [InlineData("<at id=\"0\">Ana</at> look", "@Ana look")]
    [InlineData("<blockquote><p>one</p><p>two</p></blockquote>answer", "> one\n> two\nanswer")]
    [InlineData("<pre><code>if (a &lt; b)\n  go();</code></pre>", "```\nif (a < b)\n  go();\n```")]
    [InlineData("<emoji id=\"smile\" alt=\"🙂\" title=\"Smile\"></emoji>!", "🙂!")]
    [InlineData("<table><tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></table>", "a | b\nc | d")]
    [InlineData("<script>alert(1)</script><style>p{}</style>text", "text")]
    [InlineData("&lt;script&gt;alert(1)&lt;/script&gt;", "<script>alert(1)</script>")]
    [InlineData("1 < 2 <unclosed", "1 < 2 <unclosed")]
    [InlineData("<s><b>x", "~~**x**~~")]
    [InlineData("a<!-- <b>no</b> -->b<!-- c", "ab<!-- c")]
    public void Html_becomes_markdown(string html, string expected) =>
        Assert.Equal(expected, TeamsText.ToMarkdown(html, new Dictionary<string, string>(), []));

    [Theory]
    [InlineData("<div><b>")]
    [InlineData("</p></b>")]
    [InlineData("<")]
    [InlineData("<a ")]
    [InlineData("<a \"")]
    [InlineData("<a \"' ")]
    [InlineData("<!--")]
    [InlineData("<!---->")]
    [InlineData("<ol><li>")]
    [InlineData("<blockquote>x")]
    [InlineData("<br> ")]
    [InlineData("<code>`\n")]
    public void Html_made_to_be_slow_is_not(string part)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Contains("end", TeamsText.ToMarkdown("end " + string.Concat(Enumerable.Repeat(part, 100_000)), new Dictionary<string, string>(), []), StringComparison.Ordinal);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 15);
    }

    [Fact]
    public void Subject_quotes_files_pictures_and_cards_are_kept_as_text()
    {
        var (text, files) = TeamsText.Read(JsonSerializer.Deserialize<JsonElement>("""
            {"subject":"Plan","body":{"contentType":"html","content":"<attachment id=\"q\"></attachment><p>Yes</p><img alt=\"chart\" src=\"https://graph.microsoft.com/x/$value\"><attachment id=\"f\"></attachment>"},
             "attachments":[
              {"id":"q","contentType":"messageReference","content":"{\"messagePreview\":\"Shall we?\",\"messageSender\":{\"user\":{\"displayName\":\"Ben\"}}}"},
              {"id":"f","contentType":"reference","name":"plan.docx","contentUrl":"https://example.sharepoint.com/my plan.docx"},
              {"id":"c","contentType":"application/vnd.microsoft.card.adaptive","content":"{\"type\":\"AdaptiveCard\",\"body\":[{\"type\":\"TextBlock\",\"text\":\"Build failed\"}],\"actions\":[{\"title\":\"Open\"}]}"},
              {"id":"n","contentType":"messageReference","content":"not json"}]}
            """));
        Assert.Equal("**Plan**\n> Ben: Shall we?\nYes\n📎 chart\n📎 [plan.docx](https://example.sharepoint.com/my%20plan.docx)\nBuild failed", text);
        Assert.Equal(["plan.docx", "chart"], files);
    }

    [Fact]
    public async Task Teams_channels_and_who_could_see_them()
    {
        using var export = await OpenAsync((TeamsExport.IndexName, Index));
        Assert.Equal("teams", export.Name);
        Assert.Equal("ana@example.com", export.People["u1"].Email);
        Assert.Equal([("Sales – General", false), ("Sales – Deals", true)], export.Channels.Take(2).Select(c => (c.Name, c.Private)));
        Assert.Equal(["u1", "u2"], export.Channels[0].Members);
        Assert.Equal(["Sales – Locked"], export.NotExported);

        // Nothing says that this team was public.
        Assert.True(export.Channels[2].Private);
        Assert.Equal(80, export.Channels[2].Name.Length);
        Assert.EndsWith("… – General", export.Channels[2].Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Messages_come_in_time_order_with_their_threads()
    {
        using var export = await OpenAsync((TeamsExport.IndexName, Index),
            ("channels/aa/000001.json", $$"""
                {"value":[
                  {{Message("3", null, "2020-01-03T10:00:00Z", "u1", "third")}},
                  {{Message("1", null, "2020-01-01T10:00:00.5Z", "u1", "first").TrimEnd('}')}}},"replies":[
                     {{Message("2", "1", "2020-01-02T10:00:00Z", "u2", "answer")}},
                     {{Message("9", "gone", "2020-01-02T10:00:00Z", "u2", "same time, root missing")}}]}]}
                """),
            ("channels/aa/000002.json", $$"""{"value":[{{Message("2", "1", "2020-01-02T10:00:00Z", "u2", "answer")}}]}"""),
            ("channels/aa/000003.json", "broken"),
            ("channels/aa/000004.json", """
                {"value":[
                  {"id":"5","messageType":"systemEventMessage","createdDateTime":"2020-01-04T10:00:00Z"},
                  {"id":"6","messageType":"message","createdDateTime":"2020-01-04T10:00:01Z","deletedDateTime":"2020-01-05T10:00:00Z"},
                  {"id":"7","messageType":"message","createdDateTime":"2020-01-04T10:00:02Z","from":null,"body":{"contentType":"text","content":"x"}},
                  {"id":"8","messageType":"message","createdDateTime":"2020-01-04T10:00:03Z","from":{"user":{"id":"u1"}},"body":{"contentType":"html","content":"<p></p>"}},
                  {"id":"10","messageType":"message","from":{"user":{"id":"u1"}},"body":{"contentType":"text","content":"no time"}},
                  {"id":"11","messageType":"message","createdDateTime":"2020-01-06T10:00:00Z","from":{"application":{"id":"app","displayName":"Builder"}},"body":{"contentType":"text","content":"<b>as typed</b>"}}]}
                """));
        var records = await ReadAsync(export, 0);
        var messages = records.Select(r => r.Message).OfType<SourceMessage>().ToList();
        Assert.Equal(["first", "answer", "same time, root missing", "third", "<b>as typed</b>"], messages.Select(m => m.Text));
        Assert.Equal(messages.Select(m => m.Position).Order().Distinct(), messages.Select(m => m.Position));
        Assert.Equal(new DateTimeOffset(2020, 1, 1, 10, 0, 0, 500, TimeSpan.Zero), ImportSource.At(messages[0].Position));
        Assert.Equal([null, messages[0].Position, null, null, null], messages.Select(m => m.ThreadPosition));
        Assert.Equal(("bot:app", "Builder"), (messages[4].AuthorKey, messages[4].AuthorName));
        Assert.Equal("Ana", messages[0].AuthorName);
        Assert.Equal(["deleted", "duplicate", "empty", "invalid", "no_author", "system", "unreadable"], records.Select(r => r.Skipped?.Reason).OfType<string>().Order(StringComparer.Ordinal));

        // A second try finds the same.
        Assert.Equal(messages.Select(m => m.Position), (await ReadAsync(export, 0)).Select(r => r.Message).OfType<SourceMessage>().Select(m => m.Position));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"version":2,"teams":[]}""")]
    [InlineData("broken")]
    public async Task An_index_we_do_not_know_is_refused(string index) => Assert.Equal("import_file_unreadable",
        (await Assert.ThrowsAsync<ImportFileException>(() => OpenAsync((TeamsExport.IndexName, index)))).Code);

    private static string Message(string id, string? root, string at, string user, string text) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["id"] = id,
        ["replyToId"] = root,
        ["messageType"] = "message",
        ["createdDateTime"] = at,
        ["from"] = new { user = new { id = user, displayName = user } },
        ["body"] = new { contentType = "html", content = $"<p>{text}</p>" },
    });

    private static async Task<List<SourceRecord>> ReadAsync(ImportSource export, int channel)
    {
        var records = new List<SourceRecord>();
        await foreach (var record in export.ReadChannelAsync(export.Channels[channel], TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        return records;
    }

    private static async Task<ImportSource> OpenAsync(params (string Name, string Content)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                await using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                await writer.WriteAsync(content);
            }
        }

        return await ImportSource.OpenAsync(stream, TestContext.Current.CancellationToken);
    }
}
