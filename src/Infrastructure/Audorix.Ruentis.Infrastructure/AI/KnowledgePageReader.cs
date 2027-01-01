using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Infrastructure.Integrations;
using MimeKit.Text;

namespace Audorix.Ruentis.Infrastructure.Ai;

/// <summary>
/// Reads pages that administrators approved (Phase 98). The connection is checked like any other to an address people name
/// (<see cref="PublicHttp"/>), again for each redirect.
/// </summary>
internal sealed partial class KnowledgePageReader(IHttpClientFactory clients) : IKnowledgePageReader
{
    public const string HttpClientName = "knowledge";
    private const int MaxBytes = 3 * 1024 * 1024;
    private const int MaxRedirects = 5;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public async Task<KnowledgePage> ReadAsync(Uri address, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            for (var redirects = 0; ; redirects++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                request.Headers.TryAddWithoutValidation("User-Agent", "Ruentis-Knowledge/1");
                request.Headers.TryAddWithoutValidation("Accept", "text/html, text/plain, text/markdown");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 301 and <= 308 && response.Headers.Location is { } location)
                {
                    address = new Uri(address, location);
                    if (redirects < MaxRedirects && address.Scheme is "https" or "http")
                    {
                        continue;
                    }

                    return Failed(KnowledgeErrors.Refused);
                }

                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    return Failed(KnowledgeErrors.Gone);
                }

                return response.StatusCode != HttpStatusCode.OK ? Failed(KnowledgeErrors.Refused) : await ReadAsync(response.Content, limit.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(KnowledgeErrors.Unreachable);
        }
        catch (HttpRequestException ex)
        {
            return Failed(ex.InnerException is AddressNotAllowedException ? KnowledgeErrors.NotAllowed : KnowledgeErrors.Unreachable);
        }
        catch (IOException)
        {
            return Failed(KnowledgeErrors.Unreachable); // It broke off in the middle.
        }
    }

    private static async Task<KnowledgePage> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var type = content.Headers.ContentType;
        if (type?.MediaType is not ("text/html" or "application/xhtml+xml" or "text/plain" or "text/markdown"))
        {
            return Failed(KnowledgeErrors.NoText);
        }

        using var body = new MemoryStream();
        await using (var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            var buffer = new byte[32 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                body.Write(buffer, 0, read);
                if (body.Length > MaxBytes)
                {
                    return Failed(KnowledgeErrors.TooLong);
                }
            }
        }

        var bytes = body.GetBuffer().AsSpan(0, (int)body.Length);
        var html = type.MediaType.Contains("html", StringComparison.Ordinal);
        var named = type.CharSet ?? (html && Charset().Match(Encoding.Latin1.GetString(bytes[..Math.Min(bytes.Length, 1024)])) is { Success: true } meta ? meta.Groups[1].Value : null);
        var text = Decode(bytes, named);
        var (title, found) = html ? PageText.Read(text) : (null, text);
        found = KnowledgeSource.Clean(found);
        return found.Length switch
        {
            0 => Failed(KnowledgeErrors.NoText),
            > KnowledgeSource.TextMaxLength => Failed(KnowledgeErrors.TooLong),
            _ => new KnowledgePage(title, found),
        };
    }

    private static string Decode(ReadOnlySpan<byte> bytes, string? charset)
    {
        Encoding? encoding = null;
        try
        {
            var name = charset?.Trim('"', '\'', ' ') ?? "utf-8";
            encoding = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            // An unknown name: nearly every page is UTF-8.
        }

        return (encoding ?? Encoding.UTF8).GetString(bytes).TrimStart('\uFEFF');
    }

    private static KnowledgePage Failed(string error) => new(null, string.Empty, error);

    [GeneratedRegex("""<meta[^>]{0,200}charset\s*=\s*["']?([A-Za-z0-9_-]{1,40})""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Charset();
}

/// <summary>The readable text of a web page: its main part when it marks one, without menus and scripts.</summary>
internal static class PageText
{
    private static readonly HashSet<string> Left = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "nav", "footer", "aside", "select", "button", "iframe", "textarea", "dialog",
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "blockquote", "br", "dd", "details", "div", "dl", "dt", "figcaption", "figure", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr",
        "li", "main", "ol", "p", "pre", "section", "summary", "table", "tr", "ul",
    };

    public static (string? Title, string Text) Read(string html)
    {
        var (all, main, title) = (new StringBuilder(), new StringBuilder(), new StringBuilder());
        var (left, inMain, inPre, inTitle, titleDone) = (0, 0, 0, false, false);
        using var source = new StringReader(html);
        var tokens = new HtmlTokenizer(source);
        while (tokens.ReadNextToken(out var token))
        {
            switch (token)
            {
                case HtmlTagToken tag:
                    var open = tag.IsEndTag ? -1 : tag.IsEmptyElement ? 0 : 1;
                    if (Left.Contains(tag.Name))
                    {
                        left = Math.Max(0, left + open);
                    }
                    else if (tag.Name.Equals("title", StringComparison.OrdinalIgnoreCase))
                    {
                        inTitle = open > 0 && left == 0 && !titleDone; // Later ones belong to pictures.
                        titleDone |= open < 0;
                    }
                    else if (left == 0)
                    {
                        if (tag.Name.ToLowerInvariant() is "main" or "article")
                        {
                            inMain = Math.Max(0, inMain + open);
                        }
                        else if (tag.Name.Equals("pre", StringComparison.OrdinalIgnoreCase))
                        {
                            inPre = Math.Max(0, inPre + open);
                        }

                        Write(Mark(tag));
                    }

                    break;
                case HtmlDataToken data when inTitle:
                    title.Append(data.Data);
                    break;
                case HtmlDataToken data when left == 0:
                    Words(data.Data);
                    break;
            }
        }

        var text = Lines(main);
        var name = string.Join(' ', title.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (name.Length > 0 ? name : null, text.Length > 0 ? text : Lines(all));

        void Write(string? value)
        {
            all.Append(value);
            if (inMain > 0)
            {
                main.Append(value);
            }
        }

        // Line breaks in the source of a page mean nothing, except in preformatted text.
        void Words(string value)
        {
            var words = inPre > 0 ? value : Spaces(value);
            Write(inPre == 0 && all.Length > 0 && all[^1] is ' ' or '\n' ? words.TrimStart(' ') : words);
        }
    }

    private static string? Mark(HtmlTagToken tag)
    {
        var name = tag.Name.ToLowerInvariant();
        if (!Blocks.Contains(name))
        {
            return name is "td" or "th" && tag.IsEndTag ? " | " : null;
        }

        return tag.IsEndTag ? name is "li" or "tr" or "dt" or "dd" ? null : "\n" : name switch
        {
            "li" => "\n- ",
            ['h', >= '1' and <= '6'] => "\n\n" + new string('#', name[1] - '0') + " ",
            "p" => "\n\n",
            _ => "\n",
        };
    }

    private static string Spaces(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (!char.IsWhiteSpace(c))
            {
                text.Append(c);
            }
            else if (text.Length == 0 || text[^1] != ' ')
            {
                text.Append(' ');
            }
        }

        return text.ToString();
    }

    /// <summary>Without spaces around lines, and with one empty line at most.</summary>
    private static string Lines(StringBuilder text)
    {
        var lines = new StringBuilder(text.Length);
        var empty = true;
        foreach (var line in text.ToString().Split('\n'))
        {
            var clean = line.TrimEnd().TrimEnd('|').TrimEnd();
            clean = clean.StartsWith(' ') && !clean.StartsWith("  ", StringComparison.Ordinal) ? clean[1..] : clean;
            if (clean.Trim() is "" or "-" || clean.Trim().All(c => c == '#'))
            {
                if (!empty)
                {
                    lines.Append('\n');
                }

                empty = true;
                continue;
            }

            lines.Append(clean).Append('\n');
            empty = false;
        }

        return lines.ToString().Trim();
    }
}
