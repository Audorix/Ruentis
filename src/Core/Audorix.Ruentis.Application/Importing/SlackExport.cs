using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Importing;

/// <summary>
/// Reads the ZIP a Slack workspace owner downloads (Phase 80).
/// </summary>
public sealed class SlackExport : ImportSource
{
    private readonly Dictionary<string, List<ZipArchiveEntry>> _days;

    private SlackExport(ZipArchive zip) : base(zip) =>
        _days = zip.Entries
            .Where(e => e.FullName.Count(c => c == '/') == 1 && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.FullName[..e.FullName.IndexOf('/', StringComparison.Ordinal)], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Name, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

    public override string Name => WorkspaceImport.Slack;

    internal static async Task<SlackExport> ReadAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        var export = new SlackExport(zip);
        var users = await export.ReadListAsync("users.json", required: true, cancellationToken).ConfigureAwait(false);
        var channels = await export.ReadListAsync("channels.json", required: true, cancellationToken).ConfigureAwait(false);
        var groups = await export.ReadListAsync("groups.json", required: false, cancellationToken).ConfigureAwait(false);
        export.People = users.Select(Person).OfType<SourcePerson>().DistinctBy(p => p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);
        export.Channels = channels.Select(c => Channel(c, false)).Concat(groups.Select(g => Channel(g, true))).OfType<SourceChannel>().DistinctBy(c => c.Id).ToList();
        export.DirectConversations = (await export.ReadListAsync("dms.json", required: false, cancellationToken).ConfigureAwait(false)).Count
            + (await export.ReadListAsync("mpims.json", required: false, cancellationToken).ConfigureAwait(false)).Count;
        return export;
    }

    /// <summary>The channel's records in time order, one day file at a time.</summary>
    public override async IAsyncEnumerable<SourceRecord> ReadChannelAsync(
        SourceChannel channel, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        long last = 0;
        var latest = Now;
        foreach (var day in _days.GetValueOrDefault(channel.Name) ?? [])
        {
            IReadOnlyList<JsonElement>? items = null;
            try
            {
                items = await ReadListAsync(day, cancellationToken).ConfigureAwait(false);
            }
            catch (ImportFileException)
            {
                // One damaged day does not stop the rest; the report names it.
            }

            if (items is null)
            {
                yield return new SourceRecord(null, new SourceSkip(null, "unreadable", day.FullName));
                continue;
            }

            foreach (var (item, position) in items.Select(i => (i, Position: Position(Text(i, "ts")))).OrderBy(i => i.Position ?? 0))
            {
                var at = position is { } p ? At(p) : (DateTimeOffset?)null;
                if (position is null || position > latest)
                {
                    yield return new SourceRecord(null, new SourceSkip(null, "invalid", Text(item, "ts")));
                    continue;
                }

                if (position <= last)
                {
                    yield return new SourceRecord(null, new SourceSkip(at, "duplicate", null));
                    continue;
                }

                last = position.Value;
                var record = Read(item, position.Value);
                yield return record;
                foreach (var file in record.Message?.Files ?? [])
                {
                    yield return new SourceRecord(null, new SourceSkip(at, "file", file));
                }
            }
        }
    }

    private SourceRecord Read(JsonElement item, long position)
    {
        SourceRecord Skip(string reason, string? detail = null) => new(null, new SourceSkip(At(position), reason, detail));

        var subtype = Text(item, "subtype");
        if (subtype == "tombstone")
        {
            return Skip("deleted");
        }

        if (Text(item, "type") is not (null or "message") || subtype is not (null or "thread_broadcast" or "me_message" or "bot_message" or "file_share")
            || (item.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.True))
        {
            return Skip("system", subtype);
        }

        var profile = Part(item, "user_profile");
        var bot = Part(item, "bot_profile");
        string key;
        string? name;
        if (Text(item, "user") is { } user)
        {
            key = Clean(user, 80);
            name = People.GetValueOrDefault(user)?.Name ?? Text(profile, "display_name") ?? Text(profile, "real_name") ?? Text(item, "username") ?? Text(bot, "name");
        }
        else
        {
            name = Text(item, "username") ?? Text(bot, "name");
            if ((Text(item, "bot_id") ?? name) is not { } id)
            {
                return Skip("no_author");
            }

            key = "bot:" + Clean(id, 80);
        }

        var files = List(item, "files").Select(f => Text(f, "name") ?? Text(f, "title") ?? "file").Select(n => Clean(n, 200)).ToList();
        var text = SlackText.ToMarkdown(Text(item, "text") ?? string.Empty, id => People.GetValueOrDefault(id)?.Name).Trim();
        if (text.Length == 0)
        {
            text = string.Join('\n', List(item, "attachments")
                .Select(a => Text(a, "fallback") ?? Text(a, "text") ?? Text(a, "title")).OfType<string>()
                .Select(a => SlackText.ToMarkdown(a, id => People.GetValueOrDefault(id)?.Name).Trim())).Trim();
        }

        text = string.Join('\n', files.Select(f => "📎 " + f).Prepend(text).Where(t => t.Length > 0));
        text = new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());
        if (text.Trim().Length == 0)
        {
            return Skip("empty");
        }

        var thread = Position(Text(item, "thread_ts"));
        return new SourceRecord(new SourceMessage(position, key, Clean(name ?? key, 80), text, thread == position ? null : thread, subtype == "thread_broadcast",
            Position(Text(Part(item, "edited"), "ts")), files, List(item, "reactions").Count), null);
    }

    private static SourcePerson? Person(JsonElement item)
    {
        if (Text(item, "id") is not { } id)
        {
            return null;
        }

        var profile = Part(item, "profile");
        var name = Text(profile, "display_name") ?? Text(profile, "real_name") ?? Text(item, "real_name") ?? Text(item, "name") ?? id;
        return new SourcePerson(id, Clean(name, 80), Text(profile, "email"));
    }

    private static SourceChannel? Channel(JsonElement item, bool isPrivate)
    {
        if (Text(item, "id") is not { Length: <= 40 } id || Text(item, "name") is not { } name)
        {
            return null;
        }

        var created = item.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var seconds) && seconds is > 0 and < 4102444800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : (DateTimeOffset?)null;
        var description = Text(Part(item, "purpose"), "value") ?? Text(Part(item, "topic"), "value");
        return new SourceChannel(id, name, isPrivate, item.TryGetProperty("is_archived", out var a) && a.ValueKind == JsonValueKind.True,
            description, created, Strings(item, "members"));
    }

    /// <summary>"1616161616.000200" in microseconds; exact, unlike a floating point number.</summary>
    private static long? Position(string? ts)
    {
        var parts = ts?.Split('.');
        return parts is { Length: 1 or 2 } && parts[0].Length is > 0 and <= 11 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? parts.Length == 1 ? seconds * 1_000_000
                : parts[1].Length is > 0 and <= 6 && long.TryParse(parts[1].PadRight(6, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out var micros)
                    ? (seconds * 1_000_000) + micros
                    : null
            : null;
    }

}
