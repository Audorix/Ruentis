using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Importing;

/// <summary>
/// Reads the ZIP our script <c>export-teams.ps1</c> writes (Phase 168, ADR-071): an index with teams, channels
/// and people, and for each channel the answers of Microsoft Graph as they came.
/// </summary>
public sealed class TeamsExport : ImportSource
{
    public const string IndexName = "ruentis-teams.json";
    private const int FormatVersion = 1;

    /// <summary>Of one channel. Its messages come in no useful order, so they are sorted in memory.</summary>
    private const int MaxChannelMessages = 2_000_000;

    private const long MaxChannelLength = 512L * 1024 * 1024;

    private readonly Dictionary<string, List<ZipArchiveEntry>> _pages;
    private readonly Dictionary<string, string> _folders = new(StringComparer.Ordinal);

    private TeamsExport(ZipArchive zip) : base(zip) =>
        _pages = zip.Entries
            .Where(e => e.FullName.StartsWith("channels/", StringComparison.Ordinal) && e.FullName.EndsWith(".json", StringComparison.Ordinal))
            .GroupBy(e => e.FullName[..e.FullName.LastIndexOf('/')], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Name, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    public override string Name => WorkspaceImport.Teams;

    internal static async Task<TeamsExport> ReadAsync(ZipArchive zip, ZipArchiveEntry index, CancellationToken cancellationToken)
    {
        var root = await ReadJsonAsync(index, cancellationToken).ConfigureAwait(false);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number) || number != FormatVersion)
        {
            throw new ImportFileException("import_file_unreadable");
        }

        var export = new TeamsExport(zip);
        export.People = List(root, "people").Where(p => Text(p, "id") is not null)
            .Select(p => new SourcePerson(Clean(Text(p, "id")!, 80), Clean(Text(p, "name") ?? "?", 80), Text(p, "email")))
            .DistinctBy(p => p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);
        var channels = new List<SourceChannel>();
        var missing = new List<string>();
        foreach (var team in List(root, "teams"))
        {
            foreach (var channel in List(team, "channels"))
            {
                if (Text(channel, "id") is not { Length: <= 100 } id || Text(channel, "name") is not { } name || export._folders.ContainsKey(id))
                {
                    continue;
                }

                var title = Title(Text(team, "name") ?? "Team", name);
                if (IsTrue(channel, "failed") || Text(channel, "folder") is not { } folder)
                {
                    missing.Add(title);
                    continue;
                }

                export._folders[id] = "channels/" + folder;

                // Only a standard channel of a public team was open to everyone. When in doubt it is private.
                var open = Text(channel, "type") == "standard" && string.Equals(Text(team, "visibility"), "public", StringComparison.OrdinalIgnoreCase);
                channels.Add(new SourceChannel(id, title, !open, IsTrue(team, "archived") || IsTrue(channel, "archived"),
                    Text(channel, "description"), Time(channel, "created"), Strings(channel, "members").Select(m => Clean(m, 80)).ToList()));
            }
        }

        (export.Channels, export.NotExported) = (channels, missing);
        return export;
    }

    public override async IAsyncEnumerable<SourceRecord> ReadChannelAsync(
        SourceChannel channel, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var found = new List<Found>();
        var damaged = new List<string>();
        long length = 0;
        foreach (var page in _pages.GetValueOrDefault(_folders[channel.Id]) ?? [])
        {
            List<Found>? read = null;
            try
            {
                read = ReadPage(await ReadJsonAsync(page, cancellationToken).ConfigureAwait(false));
            }
            catch (ImportFileException)
            {
                // One damaged part does not stop the rest; the report names it.
                damaged.Add(page.FullName);
            }

            found.AddRange(read ?? []);
            length += read?.Sum(f => (long)f.Text.Length) ?? 0;
            if (found.Count > MaxChannelMessages || length > MaxChannelLength)
            {
                throw new ImportFileException("import_too_many_files");
            }
        }

        foreach (var page in damaged)
        {
            yield return new SourceRecord(null, new SourceSkip(null, "unreadable", page));
        }

        var seen = new HashSet<(string? Root, string Id)>();
        var roots = new Dictionary<string, long>(StringComparer.Ordinal);
        long last = 0;
        var latest = Now;

        // By time, then by id, so that a second try finds the same order.
        foreach (var item in found.OrderBy(f => f.At).ThenBy(f => f.Root is not null).ThenBy(f => f.Root, StringComparer.Ordinal).ThenBy(f => f.Id, StringComparer.Ordinal))
        {
            var at = item.At > 0 ? At(item.At) : (DateTimeOffset?)null;
            if (item.At <= 0 || item.At > latest || item.Id is not { } id)
            {
                yield return new SourceRecord(null, new SourceSkip(null, "invalid", null));
                continue;
            }

            if (!seen.Add((item.Root, id)))
            {
                yield return new SourceRecord(null, new SourceSkip(at, "duplicate", null));
                continue;
            }

            if (item.Skip is { } reason)
            {
                yield return new SourceRecord(null, new SourceSkip(at, reason, null));
                continue;
            }

            // Teams counts milliseconds: two messages can have the same time, but not the same position.
            last = Math.Max(item.At, last + 1);
            if (item.Root is null)
            {
                roots[id] = last;
            }

            var thread = item.Root is { } root && roots.TryGetValue(root, out var position) ? position : (long?)null;
            yield return new SourceRecord(new SourceMessage(last, item.AuthorKey, item.AuthorName, item.Text, thread, false, item.Edited, item.Files, item.Reactions), null);
            foreach (var file in item.Files)
            {
                yield return new SourceRecord(null, new SourceSkip(at, "file", file));
            }
        }
    }

    /// <summary>A page of messages, each with the replies that came with it.</summary>
    private List<Found> ReadPage(JsonElement page) =>
        List(page, "value").SelectMany(message => List(message, "replies").Prepend(message)).Select(Read).ToList();

    private Found Read(JsonElement item)
    {
        var (id, root, at) = (Text(item, "id"), Text(item, "replyToId"), Position(Time(item, "createdDateTime")) ?? 0);
        Found Skip(string reason) => new(at, id, root, reason, string.Empty, string.Empty, string.Empty, null, [], 0);

        if (Text(item, "messageType") != "message")
        {
            return Skip("system");
        }

        if (Text(item, "deletedDateTime") is not null)
        {
            return Skip("deleted");
        }

        var from = Part(item, "from");
        var (author, prefix) = Text(Part(from, "user"), "id") is not null ? (Part(from, "user"), string.Empty)
            : Text(Part(from, "application"), "id") is not null ? (Part(from, "application"), "bot:") : (Part(from, "device"), "bot:");
        if (Text(author, "id") is not { } authorId)
        {
            return Skip("no_author");
        }

        var (text, files) = TeamsText.Read(item);
        if (text.Length == 0)
        {
            return Skip("empty");
        }

        var key = Clean(authorId, 80);
        var name = (prefix.Length == 0 ? People.GetValueOrDefault(key)?.Name : null) ?? Text(author, "displayName") ?? key;
        return new Found(at, id, root, null, prefix + key, Clean(name, 80), text, Position(Time(item, "lastEditedDateTime")),
            files.Select(f => Clean(f, 200)).ToList(), List(item, "reactions").Count);
    }

    /// <summary>"Team – Channel": every team has a channel called General. A long team name is cut, not the channel's.</summary>
    private static string Title(string team, string channel)
    {
        (team, channel) = (Clean(team, 200), Clean(channel, 60));
        var room = Conversation.ChannelNameMaxLength - channel.Length - 3;
        return $"{(team.Length > room ? team[..(room - 1)].Trim() + "…" : team)} – {channel}";
    }

    private static bool IsTrue(JsonElement item, string name) => Part(item, name).ValueKind == JsonValueKind.True;

    private static DateTimeOffset? Time(JsonElement item, string name) =>
        DateTimeOffset.TryParse(Text(item, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
        && time > DateTimeOffset.UnixEpoch ? time : null;

    private static long? Position(DateTimeOffset? time) => time is { } t ? (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10 : null;

    /// <param name="Skip">Why it is left out; null for a message.</param>
    private sealed record Found(
        long At, string? Id, string? Root, string? Skip, string AuthorKey, string AuthorName, string Text, long? Edited, IReadOnlyList<string> Files, int Reactions);
}
