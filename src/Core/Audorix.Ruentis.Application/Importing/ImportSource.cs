using System.IO.Compression;
using System.Text.Json;
using Audorix.Ruentis.Application.Common;

namespace Audorix.Ruentis.Application.Importing;

/// <summary>The file is not a readable export; <see cref="Code"/> says why.</summary>
public sealed class ImportFileException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed record SourcePerson(string Id, string Name, string? Email);

public sealed record SourceChannel(string Id, string Name, bool Private, bool Archived, string? Description, DateTimeOffset? CreatedAtUtc, IReadOnlyList<string> Members);

/// <param name="Position">The time in microseconds; unique and rising within a channel.</param>
/// <param name="AuthorKey">A user id of the source, or <c>bot:…</c> for apps.</param>
/// <param name="Files">Names of attached files; an export has no files.</param>
public sealed record SourceMessage(
    long Position, string AuthorKey, string AuthorName, string Text, long? ThreadPosition, bool Broadcast, long? EditedPosition,
    IReadOnlyList<string> Files, int Reactions);

/// <param name="Reason"><c>system</c>, <c>deleted</c>, <c>empty</c>, <c>no_author</c>, <c>invalid</c>, <c>duplicate</c>, <c>file</c>, <c>unreadable</c> or <c>not_exported</c>.</param>
public sealed record SourceSkip(DateTimeOffset? At, string Reason, string? Detail);

/// <summary>Either a message to import or a record that is left out.</summary>
public sealed record SourceRecord(SourceMessage? Message, SourceSkip? Skipped);

/// <summary>
/// An export file of another chat product (Phases 80 and 168). The dry run and the import use the same
/// reader, so the report says exactly what the import does. Nothing is unpacked to disk and sizes are
/// limited, because the file comes from outside.
/// </summary>
public abstract class ImportSource : IDisposable
{
    public const int MaxMessageLength = 20000;

    /// <summary>The name dates from when Slack was the only source; clients know it.</summary>
    private const string NotAnExport = "import_not_slack_export";

    private const long MaxFileLength = 128L * 1024 * 1024;
    private const int MaxEntries = 500_000;

    /// <summary>Of one file, which is one part of a channel, or a list of people or channels.</summary>
    private const int MaxItems = 500_000;

    private const int MaxTokens = 10_000_000;
    private const long MaxTotalLength = 20L * 1024 * 1024 * 1024;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 128, AllowTrailingCommas = true };

    private readonly ZipArchive _zip;

    protected ImportSource(ZipArchive zip) => _zip = zip;

    /// <summary>The product, as kept with every imported message.</summary>
    public abstract string Name { get; }

    public IReadOnlyDictionary<string, SourcePerson> People { get; protected set; } = new Dictionary<string, SourcePerson>();

    public IReadOnlyList<SourceChannel> Channels { get; protected set; } = [];

    /// <summary>Channels the export names but could not read.</summary>
    public IReadOnlyList<string> NotExported { get; protected set; } = [];

    /// <summary>Direct and group messages in the file; they are never imported.</summary>
    public int DirectConversations { get; protected set; }

    /// <summary>Opens the file as what it is: a Slack export, or one of our script for Microsoft Teams.</summary>
    public static async Task<ImportSource> OpenAsync(Stream file, CancellationToken cancellationToken)
    {
        ZipArchive? zip = null;
        try
        {
            if (!ZipLimits.HasAtMost(file, MaxEntries))
            {
                throw new ImportFileException("import_too_many_files");
            }

            file.Position = 0;
            zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Sum(e => (decimal)e.Length) > MaxTotalLength)
            {
                throw new ImportFileException("import_too_many_files");
            }

            return zip.GetEntry(TeamsExport.IndexName) is { } index
                ? await TeamsExport.ReadAsync(zip, index, cancellationToken).ConfigureAwait(false)
                : await SlackExport.ReadAsync(zip, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            zip?.Dispose();
            throw new ImportFileException(NotAnExport);
        }
        catch
        {
            zip?.Dispose();
            throw;
        }
    }

    /// <summary>The channel's records in time order.</summary>
    public abstract IAsyncEnumerable<SourceRecord> ReadChannelAsync(SourceChannel channel, CancellationToken cancellationToken);

    public static DateTimeOffset At(long position) => DateTimeOffset.UnixEpoch.AddTicks(position * 10);

    public void Dispose()
    {
        _zip.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The latest time a message can have.</summary>
    private protected static long Now => (DateTimeOffset.UtcNow.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;

    private protected async Task<IReadOnlyList<JsonElement>> ReadListAsync(string name, bool required, CancellationToken cancellationToken)
    {
        var entry = _zip.GetEntry(name);
        return entry is null
            ? required ? throw new ImportFileException(NotAnExport) : []
            : await ReadListAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private protected static async Task<IReadOnlyList<JsonElement>> ReadListAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        var list = await ReadJsonAsync(entry, cancellationToken).ConfigureAwait(false);
        return list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList()
            : throw new ImportFileException("import_file_unreadable");
    }

    private protected static async Task<JsonElement> ReadJsonAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > MaxFileLength)
        {
            throw new ImportFileException("import_file_unreadable");
        }

        try
        {
            // The declared size can be wrong: count what really comes out.
            using var content = new MemoryStream();
            var source = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var _ = source.ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (content.Length + read > MaxFileLength)
                {
                    throw new ImportFileException("import_file_unreadable");
                }

                content.Write(buffer, 0, read);
            }

            if (!IsSmallEnough(content.GetBuffer().AsSpan(0, (int)content.Length)))
            {
                throw new ImportFileException("import_file_unreadable");
            }

            content.Position = 0;
            using var document = JsonDocument.Parse(content, Options);
            return document.RootElement.Clone();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new ImportFileException("import_file_unreadable");
        }
    }

    /// <summary>Every value takes far more memory than its text, so they are counted before they are read (Phase 163).</summary>
    private static bool IsSmallEnough(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = Options.MaxDepth, AllowTrailingCommas = Options.AllowTrailingCommas });
        int tokens = 0, items = 0;
        while (reader.Read())
        {
            if (++tokens > MaxTokens || (reader is { TokenType: JsonTokenType.StartObject, CurrentDepth: 1 } && ++items > MaxItems))
            {
                return false;
            }
        }

        return true;
    }

    private protected static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text && text.Trim().Length > 0 ? text : null;

    private protected static JsonElement Part(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private protected static List<JsonElement> List(JsonElement item, string name) =>
        Part(item, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList() : [];

    private protected static List<string> Strings(JsonElement item, string name) =>
        Part(item, name) is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).ToList()
            : [];

    private protected static string Clean(string value, int maxLength)
    {
        var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        text = text.Length > maxLength ? text[..maxLength].Trim() : text;
        return text.Length == 0 ? "?" : text;
    }
}
