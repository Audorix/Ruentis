using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Infrastructure.Ai;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Reading web pages and documents for approved knowledge (Phase 98).</summary>
public sealed class KnowledgeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_page_gives_its_main_text_without_menus_and_scripts()
    {
        var (title, text) = PageText.Read("""
            <!doctype html><html><head><title> Returns &amp;
              refunds </title><style>p { color: red }</style><script>var a = "<p>no</p>";</script></head>
            <body><nav><a href="/">Home</a></nav><header>Shop</header>
            <main><h1>Returns</h1><p>Send it back within <b>30</b>
              days.</p><ul><li>Unused</li><li>With the <i>receipt</i></li></ul>
            <table><tr><th>Country</th><th>Cost</th></tr><tr><td>Spain</td><td>&euro;5</td></tr></table>
            <pre>a
              b</pre><svg><title>icon</title></svg></main><footer>© Shop</footer></body></html>
            """);
        Assert.Equal("Returns & refunds", title);
        Assert.Equal("# Returns\n\nSend it back within 30 days.\n\n- Unused\n- With the receipt\n\nCountry | Cost\nSpain | €5\n\na\n  b", text);

        // Without a main part, everything but the menus.
        Assert.Equal("Shop\nHello", string.Join('\n', PageText.Read("<div>Shop</div><nav>Menu</nav><div>Hello</div>").Text.Split('\n').Where(l => l.Length > 0)));
        Assert.Equal((null, string.Empty), PageText.Read("<script>document.write('x')</script>"));
    }

    [Fact]
    public void A_page_made_of_brackets_is_read_quickly()
    {
        var clock = Stopwatch.StartNew();
        PageText.Read(new string('<', 1_000_000));
        PageText.Read(string.Concat(Enumerable.Repeat("<div>", 200_000)));
        PageText.Read("<p " + new string('a', 1_000_000));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }

    [Fact]
    public async Task Redirects_answers_and_character_sets_are_understood()
    {
        var reader = new KnowledgePageReader(new Clients(request => request.RequestUri!.AbsolutePath switch
        {
            "/old" => new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("/new", UriKind.Relative) } },
            "/new" => Page("<p>Café</p>"u8.ToArray(), "text/html"),
            "/latin" => Page(Encoding.Latin1.GetBytes("<meta charset=\"iso-8859-1\"><p>Café</p>"), "text/html"),
            "/plain" => Page("a < b"u8.ToArray(), "text/plain"),
            "/loop" => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("/loop", UriKind.Relative) } },
            "/file" => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("file:///etc/passwd") } },
            "/gone" => new HttpResponseMessage(HttpStatusCode.Gone),
            "/private" => new HttpResponseMessage(HttpStatusCode.Forbidden),
            "/picture" => Page([1, 2, 3], "image/png"),
            "/empty" => Page("<script>app()</script>"u8.ToArray(), "text/html"),
            "/long" => Page(Encoding.ASCII.GetBytes(new string('a', 100_001)), "text/plain"),
            "/huge" => Page(new byte[4_000_000], "text/html"),
            _ => throw new HttpRequestException("down"),
        }));
        foreach (var (path, text) in new[] { ("old", "Café"), ("latin", "Café"), ("plain", "a < b") })
        {
            Assert.Equal((text, null), (await ReadAsync(path)) is var page ? (page.Text, page.Error) : default);
        }

        foreach (var (path, code) in new[]
        {
            ("loop", KnowledgeErrors.Refused), ("file", KnowledgeErrors.Refused), ("gone", KnowledgeErrors.Gone), ("private", KnowledgeErrors.Refused), ("picture", KnowledgeErrors.NoText),
            ("empty", KnowledgeErrors.NoText), ("long", KnowledgeErrors.TooLong), ("huge", KnowledgeErrors.TooLong), ("down", KnowledgeErrors.Unreachable),
        })
        {
            Assert.Equal((path, code), (path, (await ReadAsync(path)).Error));
        }

        Task<KnowledgePage> ReadAsync(string path) => reader.ReadAsync(new Uri($"https://help.example.org/{path}"), Ct);
        static HttpResponseMessage Page(byte[] body, string type) =>
            new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue(type) } } };
    }

    [Fact]
    public async Task Word_and_text_files_give_their_text_and_others_are_refused()
    {
        const string body = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"><w:body>
            <w:p><w:pPr><w:pStyle w:val="Heading2"/></w:pPr><w:r><w:t>Returns</w:t></w:r></w:p>
            <w:p><w:r><w:t xml:space="preserve">Within </w:t></w:r><w:r><w:t>30 days</w:t><w:br/><w:t>A &amp; B</w:t></w:r><w:del><w:r><w:delText>old</w:delText></w:r></w:del></w:p>
            <mc:AlternateContent><mc:Choice><w:p><w:r><w:t>Box</w:t></w:r></w:p></mc:Choice><mc:Fallback><w:p><w:r><w:t>Box</w:t></w:r></w:p></mc:Fallback></mc:AlternateContent>
            </w:body></w:document>
            """;
        Assert.Equal("## Returns\nWithin 30 days\nA & B\nBox\n", KnowledgeFile.Read("Returns.DOCX", await WordAsync(body)));
        Assert.Equal("Café", KnowledgeFile.Read("a.md", new MemoryStream([0xEF, 0xBB, 0xBF, .. "Café"u8])));
        Assert.Equal("Café", KnowledgeFile.Read("a.txt", new MemoryStream([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Café")]))); // Notepad's "Unicode".
        Refused("knowledge_file_type", "a.pdf", new MemoryStream("%PDF"u8.ToArray()));
        Refused("knowledge_file_unreadable", "a.txt", new MemoryStream([0x43, 0xE9]));
        Refused("knowledge_file_unreadable", "a.docx", new MemoryStream("not a zip"u8.ToArray()));
        Refused("knowledge_file_unreadable", "a.docx", await WordAsync("<w:document"));
        Refused("knowledge_file_unreadable", "a.docx", await WordAsync("<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><a>&x;</a>"));

        static void Refused(string code, string name, Stream file) => Assert.Equal(code, Assert.Throws<RequestValidationException>(() => KnowledgeFile.Read(name, file)).Errors["file"][0]);
        static async Task<Stream> WordAsync(string xml)
        {
            var file = new MemoryStream();
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                await using var part = new StreamWriter(await zip.CreateEntry("word/document.xml").OpenAsync(Ct));
                await part.WriteAsync(xml);
            }

            return file;
        }
    }

    private sealed class Clients(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
