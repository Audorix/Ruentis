using System.Text.Json;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <summary>Which groups a directory asks for. Only comparisons with "eq", joined by "and".</summary>
public sealed partial record ScimGroupFilter(Guid? Id = null, string? NormalizedName = null, string? ExternalId = null, Guid? MemberId = null, bool Nothing = false)
{
    [GeneratedRegex("""
        \G\s*(?:urn:ietf:params:scim:schemas:core:2\.0:Group:)?(?<name>id|displayName|externalId|members(?:\.value)?)\s+eq\s+(?<value>"(?:\\.|[^"\\])*"|[^\s"]+)\s*(?<more>\s+and\s+|$)
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Clause();

    public static ScimGroupFilter Parse(string? text) =>
        ScimFilter.Read(text, Clause(), "id, displayName, externalId and members").Aggregate(new ScimGroupFilter(), (filter, c) => filter.With(c.Name, c.Value));

    private ScimGroupFilter With(string name, string value)
    {
        var normalized = DirectoryGroup.Normalize(value);
        return name switch
        {
            "ID" => Guid.TryParse(value, out var id) && (Id ?? id) == id ? this with { Id = id } : this with { Nothing = true },
            "DISPLAYNAME" => (NormalizedName ?? normalized) == normalized ? this with { NormalizedName = normalized } : this with { Nothing = true },
            "EXTERNALID" => (ExternalId ?? value) == value ? this with { ExternalId = value } : this with { Nothing = true },
            _ => Guid.TryParse(value, out var member) && (MemberId ?? member) == member ? this with { MemberId = member } : this with { Nothing = true },
        };
    }
}

/// <summary>What a request says about a group. Without <see cref="ReplacesMembers"/>, everyone not mentioned stays.</summary>
/// <param name="DisplayName">Null: not mentioned.</param>
/// <param name="ReplacesMembers">Only <see cref="Added"/> are in the group afterwards.</param>
public sealed record ScimGroupChanges(
    string? DisplayName, string? ExternalId, bool SetsExternalId, bool ReplacesMembers, IReadOnlyCollection<Guid> Added, IReadOnlyCollection<Guid> Removed);

public static partial class ScimGroupReader
{
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group:";
    private const int MaxOperations = 1000;

    [GeneratedRegex("""^members\s*\[\s*value\s+eq\s+"?(?<id>[^"\]\s]+)"?\s*\]$""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneMember();

    /// <summary>A whole group, for POST and PUT.</summary>
    public static ScimGroupChanges ReadGroup(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw ScimException.Syntax("The request must contain a group.");
        }

        // Without "members", the people in it stay: emptying a group takes access away, so it has to be said.
        var state = new State { SetsExternalId = true };
        foreach (var property in body.EnumerateObject())
        {
            state.Set("REPLACE", property.Name, property.Value);
        }

        return state.DisplayName is null ? throw ScimException.Value("displayName is required.") : state.Result();
    }

    /// <summary>The changes of a PATCH, in their order.</summary>
    public static ScimGroupChanges ReadChanges(JsonElement body)
    {
        var state = new State();
        foreach (var (op, path, value) in ScimReader.ReadOperations(body, MaxOperations))
        {
            if (path.Length > 0)
            {
                state.Set(op, path, value);
            }
            else if (op == "REMOVE")
            {
                throw new ScimException(400, "noTarget", "Removing needs a path.");
            }
            else if (value is { ValueKind: JsonValueKind.Object } values)
            {
                foreach (var property in values.EnumerateObject())
                {
                    state.Set(op, property.Name, property.Value);
                }
            }
            else
            {
                throw ScimException.Value("Without a path, the value must be an object.");
            }
        }

        return state.Result();
    }

    private sealed class State
    {
        private readonly HashSet<Guid> _added = [];
        private readonly HashSet<Guid> _removed = [];

        public string? DisplayName { get; private set; }

        public string? ExternalId { get; private set; }

        public bool SetsExternalId { get; set; }

        public bool ReplacesMembers { get; private set; }

        public ScimGroupChanges Result() => new(DisplayName, ExternalId, SetsExternalId, ReplacesMembers, _added, _removed);

        /// <summary>What Ruentis does not keep is ignored.</summary>
        public void Set(string op, string path, JsonElement? value)
        {
            if (path.StartsWith(GroupSchema, StringComparison.OrdinalIgnoreCase))
            {
                path = path[GroupSchema.Length..];
            }

            switch (path.ToUpperInvariant())
            {
                case "DISPLAYNAME":
                    DisplayName = (op == "REMOVE" ? null : ScimReader.Text(value)) ?? throw ScimException.Value("displayName is required.");
                    break;
                case "EXTERNALID":
                    (ExternalId, SetsExternalId) = (op == "REMOVE" ? null : ScimReader.Text(value), true);
                    break;
                case "MEMBERS" when op == "REPLACE":
                    Clear();
                    Add(Ids(value));
                    break;
                case "MEMBERS" when op == "ADD":
                    Add(Ids(value));
                    break;
                case "MEMBERS" when value is null or { ValueKind: JsonValueKind.Null }:
                    Clear();
                    break;
                case "MEMBERS":
                    Remove(Ids(value));
                    break;
                default:
                    if (OneMember().Match(path) is { Success: true } one)
                    {
                        if (op == "REMOVE")
                        {
                            Remove([one.Groups["id"].Value]);
                        }
                        else
                        {
                            Add([one.Groups["id"].Value]);
                        }
                    }

                    break;
            }
        }

        private void Clear()
        {
            ReplacesMembers = true;
            _added.Clear();
            _removed.Clear();
        }

        private void Add(IEnumerable<string> ids)
        {
            foreach (var text in ids)
            {
                var id = Guid.TryParse(text, out var parsed) ? parsed : throw ScimException.Value("A member must be named by the id of a user.");
                _added.Add(id);
                _removed.Remove(id);
            }
        }

        /// <summary>Someone who does not exist is not in the group either.</summary>
        private void Remove(IEnumerable<string> ids)
        {
            foreach (var id in ids.Select(t => Guid.TryParse(t, out var parsed) ? parsed : Guid.Empty).Where(i => i != Guid.Empty))
            {
                _added.Remove(id);
                _removed.Add(id);
            }
        }

        private static List<string> Ids(JsonElement? value)
        {
            var entries = value switch
            {
                null or { ValueKind: JsonValueKind.Null } => [],
                { ValueKind: JsonValueKind.Array } list => list.EnumerateArray().ToList(),
                { } one => [one],
            };
            return entries.Select(e => (e.ValueKind == JsonValueKind.Object ? ScimReader.Text(ScimReader.Get(e, "value")) : ScimReader.Text(e))
                ?? throw ScimException.Value("A member must be named by the id of a user.")).ToList();
        }
    }
}
