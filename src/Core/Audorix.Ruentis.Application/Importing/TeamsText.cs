using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Audorix.Ruentis.Application.Importing;

/// <summary>
/// Turns a Teams message (HTML and attachments) into the Markdown subset messages use here (ADR-033).
/// The result is text: whatever is in the HTML, nothing of it reaches a browser as HTML.
/// </summary>
public static class TeamsText
{
    private const int MaxDepth = 60;
    private const int MaxCardLength = 4000;

    /// <summary>A tag ends before the next "&lt;", so that text made of unfinished tags is not read again and again.</summary>
    private static readonly Regex Token = new(
        """<(?<close>/)?(?<name>[a-zA-Z][a-zA-Z0-9:_-]*)(?<rest>(?:"[^"]*"|'[^']*'|[^'"<>])*)>|[^<]+|<""",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static readonly Regex Attribute = new(
        """(?<name>[a-zA-Z][a-zA-Z0-9:_-]*)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)')""", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static readonly Regex Spaces = new("[ \t\r\n\u00A0]+", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
    private static readonly Regex BlankLines = new("\n[ \n]*\n", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    /// <returns>The text, and the names of the files that belong to the message.</returns>
    public static (string Text, IReadOnlyList<string> Files) Read(JsonElement message)
    {
        var files = new List<string>();
        var quotes = new Dictionary<string, string>(StringComparer.Ordinal);
        var after = new List<string>();
        foreach (var attachment in List(message, "attachments"))
        {
            Read(attachment, files, quotes, after);
        }

        var body = Value(message, "body");
        var content = String(body, "content") ?? string.Empty;
        var text = string.Equals(String(body, "contentType"), "html", StringComparison.OrdinalIgnoreCase) ? ToMarkdown(content, quotes, files) : content;
        var parts = new List<string>();
        if (String(message, "subject")?.Trim() is { Length: > 0 } subject)
        {
            parts.Add($"**{Spaces.Replace(subject, " ")}**");
        }

        parts.Add(text);
        parts.AddRange(after);
        var all = string.Join('\n', parts.Select(p => p.Trim()).Where(p => p.Length > 0));
        return (new string(all.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray()).Trim(), files);
    }

    /// <param name="quotes">What stands for an <c>attachment</c> element, by its id.</param>
    /// <param name="files">Pictures in the text are added.</param>
    public static string ToMarkdown(string html, IReadOnlyDictionary<string, string> quotes, List<string> files)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(files);
        var open = new Stack<Element>();
        open.Push(new Element(string.Empty));
        int fixedText = 0, hidden = 0;
        foreach (Match token in Token.Matches(WithoutComments(html)))
        {
            if (!token.Groups["name"].Success)
            {
                if (hidden == 0)
                {
                    var text = WebUtility.HtmlDecode(token.Value);
                    var to = open.Peek().Text;
                    text = fixedText > 0 ? text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\u00A0', ' ') : Spaces.Replace(text, " ");
                    to.Append(fixedText == 0 && (to.Length == 0 || to[^1] is ' ' or '\n') ? text.TrimStart(' ') : text);
                }

                continue;
            }

            var name = token.Groups["name"].Value.ToLowerInvariant();
            if (token.Groups["close"].Success)
            {
                if (open.Any(e => e.Name == name))
                {
                    string closed;
                    do
                    {
                        closed = Close();
                    }
                    while (closed != name);
                }

                continue;
            }

            var attributes = token.Groups["rest"].Value;
            switch (name)
            {
                case "br":
                    open.Peek().Text.Append('\n');
                    break;
                case "hr":
                    NewLine(open.Peek().Text);
                    break;
                case "img" when hidden == 0:
                    Image(attributes);
                    break;
                case "attachment":
                    if (quotes.TryGetValue(Get(attributes, "id") ?? string.Empty, out var quote))
                    {
                        NewLine(open.Peek().Text);
                        open.Peek().Text.Append(quote).Append('\n');
                    }

                    break;
                case "emoji" or "customemoji" when hidden == 0:
                    // The sign itself is in the attribute; what is inside repeats it.
                    open.Peek().Text.Append(Get(attributes, "alt"));
                    Open(name, attributes);
                    break;
                default:
                    Open(name, attributes);
                    break;
            }
        }

        while (open.Count > 1)
        {
            Close();
        }

        return BlankLines.Replace(string.Join('\n', open.Pop().Text.ToString().Split('\n').Select(l => l.TrimEnd())), "\n\n").Trim();

        void Open(string name, string attributes)
        {
            if (attributes.EndsWith('/') || open.Count > MaxDepth)
            {
                return;
            }

            if (IsBlock(name))
            {
                NewLine(open.Peek().Text);
            }

            fixedText += IsFixed(name) ? 1 : 0;
            hidden += IsHidden(name) ? 1 : 0;
            var element = new Element(name) { Link = name == "a" ? Get(attributes, "href") : null };
            if (name == "li" && open.FirstOrDefault(e => e.Name is "ol" or "ul") is { } list)
            {
                list.Items++;
                element.Mark = list.Name == "ol" ? list.Items.ToString(CultureInfo.InvariantCulture) + ". " : "- ";
            }

            open.Push(element);
        }

        string Close()
        {
            var element = open.Pop();
            var name = element.Name;
            fixedText -= IsFixed(name) ? 1 : 0;
            hidden -= IsHidden(name) ? 1 : 0;
            var to = open.Peek().Text;
            var text = element.Text.ToString();
            if (IsHidden(name))
            {
                return name;
            }

            switch (name)
            {
                case "b" or "strong" or "h1" or "h2" or "h3" or "h4" when fixedText == 0 && !open.Any(e => e.Name is "b" or "strong" or "h1" or "h2" or "h3" or "h4"):
                    to.Append(Wrap(text, "**"));
                    break;
                case "i" or "em" when fixedText == 0 && !open.Any(e => e.Name is "i" or "em"):
                    to.Append(Wrap(text, "_"));
                    break;
                case "s" or "strike" or "del" when fixedText == 0 && !open.Any(e => e.Name is "s" or "strike" or "del"):
                    to.Append(Wrap(text, "~~"));
                    break;
                case "code" when fixedText == 0:
                    to.Append(text.Contains('\n', StringComparison.Ordinal) ? Fence(text) : Wrap(text.Replace('`', '\''), "`"));
                    break;
                case "pre" or "codeblock" when fixedText == 0:
                    to.Append(Fence(text));
                    break;
                case "a" when fixedText == 0:
                    to.Append(Link(text, element.Link));
                    break;
                case "at":
                    to.Append(text.StartsWith('@') ? text : "@" + text);
                    break;
                case "li":
                    to.Append(element.Mark).Append(text.Trim());
                    break;
                case "td" or "th":
                    to.Append(to.Length == 0 ? string.Empty : " | ").Append(text.Trim().Replace('\n', ' '));
                    break;
                case "blockquote":
                    to.Append(Quote(text));
                    break;
                default:
                    to.Append(text);
                    break;
            }

            if (IsBlock(name))
            {
                // A paragraph with nothing in it is an empty line.
                to.Append(to.Length == 0 || to[^1] != '\n' || text.Trim().Length == 0 ? "\n" : string.Empty);
            }

            return name;
        }

        void Image(string attributes)
        {
            var alt = Get(attributes, "alt")?.Trim();
            if (Get(attributes, "itemtype")?.EndsWith("/Emoji", StringComparison.OrdinalIgnoreCase) == true)
            {
                open.Peek().Text.Append(alt);
                return;
            }

            var name = string.IsNullOrEmpty(alt) ? "image" : Spaces.Replace(alt, " ");
            files.Add(name);
            open.Peek().Text.Append("📎 ").Append(name);
        }
    }

    private static string WithoutComments(string html)
    {
        int at = 0, start;
        var text = new StringBuilder();
        while ((start = html.IndexOf("<!--", at, StringComparison.Ordinal)) >= 0 && html.IndexOf("-->", start, StringComparison.Ordinal) is > 0 and var end)
        {
            text.Append(html, at, start - at);
            at = end + 3;
        }

        return at == 0 ? html : text.Append(html, at, html.Length - at).ToString();
    }

    private static void Read(JsonElement attachment, List<string> files, Dictionary<string, string> quotes, List<string> after)
    {
        var (type, name, content) = (String(attachment, "contentType") ?? string.Empty, String(attachment, "name")?.Trim(), String(attachment, "content"));
        if (type == "reference")
        {
            name = string.IsNullOrEmpty(name) ? "file" : Spaces.Replace(name, " ");
            files.Add(name);

            // The file stays in SharePoint; whoever may open it there still can.
            after.Add("📎 " + Link(name, String(attachment, "contentUrl")));
            return;
        }

        if (type is "messageReference" or "forwardedMessageReference")
        {
            var quoted = Parse(content);
            var original = type == "messageReference";
            var sender = Value(quoted, original ? "messageSender" : "originalMessageSender");
            var by = String(Value(sender, "user"), "displayName") ?? String(Value(sender, "application"), "displayName");
            var text = original ? String(quoted, "messagePreview") : ToMarkdown(String(quoted, "originalMessageContent") ?? string.Empty, new Dictionary<string, string>(), []);
            if (!string.IsNullOrWhiteSpace(text) && String(attachment, "id") is { } id)
            {
                quotes[id] = Quote(by is null ? text : $"{by}: {text}");
            }

            return;
        }

        if (type == "application/vnd.microsoft.card.codesnippet")
        {
            // Only a link to the code is in the message.
            files.Add(string.IsNullOrEmpty(name) ? "code" : name);
            after.Add("📎 " + files[^1]);
            return;
        }

        if (type.StartsWith("application/vnd.microsoft.", StringComparison.Ordinal) && Parse(content) is { ValueKind: JsonValueKind.Object } card)
        {
            var texts = new List<string>();
            Collect(card, texts, 0);
            var text = string.Join('\n', texts.Distinct(StringComparer.Ordinal));
            after.Add(text.Length > MaxCardLength ? text[..(char.IsHighSurrogate(text[MaxCardLength - 1]) ? MaxCardLength - 1 : MaxCardLength)] + "…" : text);
        }
    }

    /// <summary>The words of a card, in their order; what its buttons and pictures do is lost.</summary>
    private static void Collect(JsonElement item, List<string> texts, int depth)
    {
        if (depth > 20 || texts.Count > 200)
        {
            return;
        }

        if (item.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in item.EnumerateArray())
            {
                Collect(child, texts, depth + 1);
            }
        }
        else if (item.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in item.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    if (property.Name is not ("actions" or "buttons" or "tap" or "selectAction"))
                    {
                        Collect(property.Value, texts, depth + 1);
                    }
                }
                else if (property.Name is "title" or "subtitle" or "summary" or "text" or "value" or "activityTitle" or "activitySubtitle" or "activityText"
                    && ToMarkdown(property.Value.GetString()!, new Dictionary<string, string>(), []) is { Length: > 0 } text)
                {
                    texts.Add(text);
                }
            }
        }
    }

    private static JsonElement Parse(string? json)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "null", new JsonDocumentOptions { MaxDepth = 64 });
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string Link(string text, string? address)
    {
        var label = Spaces.Replace(text, " ").Trim();
        address = address?.Trim().Replace(" ", "%20", StringComparison.Ordinal).Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
        if (address is null || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || address.Any(char.IsControl))
        {
            return text;
        }

        return label.Length == 0 || label == address ? address
            : label.IndexOfAny(['[', ']']) < 0 ? $"[{label}]({address})" : $"{label} ({address})";
    }

    /// <summary>Marks only what is written, not the spaces around it, and each line for itself.</summary>
    private static string Wrap(string text, string mark) => string.Join('\n', text.Split('\n').Select(line =>
    {
        var core = line.Trim();
        return core.Length == 0 ? line : line[..line.IndexOf(core, StringComparison.Ordinal)] + mark + core + mark + line[(line.IndexOf(core, StringComparison.Ordinal) + core.Length)..];
    }));

    private static string Fence(string text) => $"```\n{text.Trim('\n').Replace("```", "'''", StringComparison.Ordinal)}\n```";

    private static string Quote(string text) => string.Join('\n', text.Trim().Split('\n').Select(l => "> " + l.Trim()));

    private static void NewLine(StringBuilder text)
    {
        if (text.Length > 0 && text[^1] != '\n')
        {
            text.Append('\n');
        }
    }

    private static bool IsBlock(string name) => name is "p" or "div" or "ul" or "ol" or "li" or "blockquote" or "pre" or "codeblock" or "table" or "tr"
        or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "figure" or "figcaption";

    private static bool IsFixed(string name) => name is "pre" or "codeblock";

    private static bool IsHidden(string name) => name is "script" or "style" or "head" or "emoji" or "customemoji" or "systemeventmessage";

    private static string? Get(string attributes, string name)
    {
        foreach (Match match in Attribute.Matches(attributes))
        {
            if (match.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return WebUtility.HtmlDecode(match.Groups["value"].Value);
            }
        }

        return null;
    }

    private static JsonElement Value(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static string? String(JsonElement item, string name) => Value(item, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static List<JsonElement> List(JsonElement item, string name) =>
        Value(item, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList() : [];

    private sealed class Element(string name)
    {
        public string Name { get; } = name;

        public StringBuilder Text { get; } = new();

        public string? Link { get; init; }

        /// <summary>In front of an entry of a list.</summary>
        public string? Mark { get; set; }

        /// <summary>Entries of a list so far.</summary>
        public int Items { get; set; }
    }
}
