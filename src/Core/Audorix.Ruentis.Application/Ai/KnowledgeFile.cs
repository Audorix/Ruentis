using System.IO.Compression;
using System.Text;
using System.Xml;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Application.Ai;

/// <summary>The text of an uploaded document (Phase 98): plain text, Markdown or Word.</summary>
public static class KnowledgeFile
{
    private const int MaxEntries = 10_000;

    /// <summary>Of the unpacked Word text with its markup, which is many times longer than the text.</summary>
    private const int MaxXmlCharacters = 50_000_000;

    private const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static string Read(string name, Stream file)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(file);
        file.Position = 0;
        try
        {
            return Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".txt" or ".md" or ".markdown" => ReadText(file),
                ".docx" => ReadWord(file),
                _ => throw new RequestValidationException("file", "knowledge_file_type"),
            };
        }
        catch (Exception ex) when (ex is DecoderFallbackException or InvalidDataException or XmlException or EndOfStreamException)
        {
            throw new RequestValidationException("file", "knowledge_file_unreadable");
        }
    }

    private static string ReadText(Stream file)
    {
        using var reader = new StreamReader(file, new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static string ReadWord(Stream file)
    {
        if (!ZipLimits.HasAtMost(file, MaxEntries))
        {
            throw new InvalidDataException();
        }

        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        using var content = (zip.GetEntry("word/document.xml") ?? throw new InvalidDataException()).Open();
        using var xml = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlCharacters });
        var text = new StringBuilder();
        var more = xml.Read();
        while (more && text.Length <= KnowledgeSource.TextMaxLength * 2) // Longer is refused anyway.
        {
            if (xml is { NodeType: XmlNodeType.Element, LocalName: "Fallback" })
            {
                xml.Skip(); // The same text again, for older programs.
                more = !xml.EOF;
                continue;
            }

            if (xml.NamespaceURI == Word)
            {
                if (xml.NodeType == XmlNodeType.Element)
                {
                    switch (xml.LocalName)
                    {
                        case "t" when !xml.IsEmptyElement:
                            text.Append(xml.ReadElementContentAsString());
                            continue; // It already stands on the next one.
                        case "tab":
                            text.Append('\t');
                            break;
                        case "br" or "cr":
                            text.Append('\n');
                            break;
                        case "pStyle" when xml.GetAttribute("val", Word) is { } style && style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
                            && style.Length > 7 && style[^1] is >= '1' and <= '6':
                            text.Append('#', style[^1] - '0').Append(' ');
                            break;
                    }
                }
                else if (xml is { NodeType: XmlNodeType.EndElement, LocalName: "p" })
                {
                    text.Append('\n');
                }
            }

            more = xml.Read();
        }

        return text.ToString();
    }
}
