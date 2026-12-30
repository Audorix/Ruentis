using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Application.DirectorySync;

/// <summary>An answer in the error format of SCIM (RFC 7644, 3.12). The detail is read by the administrator of the directory.</summary>
public sealed class ScimException(int status, string? scimType, string detail) : ApplicationRuleException(scimType ?? "scim_error", detail)
{
    public int Status { get; } = status;

    public string? ScimType { get; } = scimType;

    internal static ScimException Value(string detail) => new(400, "invalidValue", detail);

    internal static ScimException Syntax(string detail) => new(400, "invalidSyntax", detail);
}

/// <summary>Which people a directory asks for. Only comparisons with "eq", joined by "and".</summary>
public sealed partial record ScimFilter(Guid? Id = null, string? NormalizedUserName = null, string? ExternalId = null, string? NormalizedEmail = null, bool Nobody = false)
{
    [GeneratedRegex("""
        \G\s*(?:urn:ietf:params:scim:schemas:core:2\.0:User:)?(?<name>id|userName|externalId|emails(?:\[type\s+eq\s+"work"\])?(?:\.value)?)\s+eq\s+(?<value>"(?:\\.|[^"\\])*"|[^\s"]+)\s*(?<more>\s+and\s+|$)
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Clause();

    public static ScimFilter Parse(string? text)
    {
        return Read(text, Clause(), "id, userName, externalId and emails").Aggregate(new ScimFilter(), (filter, c) => filter.With(c.Name, c.Value));
    }

    /// <summary>The comparisons of a filter, with the names in capital letters.</summary>
    internal static IEnumerable<(string Name, string Value)> Read(string? text, Regex clause, string names)
    {
        for (var (position, more) = (0, !string.IsNullOrWhiteSpace(text)); more;)
        {
            var match = text!.Length <= 1000 ? clause.Match(text, position) : Match.Empty;
            if (!match.Success)
            {
                throw new ScimException(400, "invalidFilter", $"Only {names} can be searched, with \"eq\" and \"and\".");
            }

            yield return (match.Groups["name"].Value.ToUpperInvariant(), Read(match.Groups["value"].Value));
            position = match.Index + match.Length;
            more = match.Groups["more"].Value.Trim().Length > 0;
        }
    }

    private ScimFilter With(string name, string value)
    {
        var normalized = DirectoryPerson.Normalize(value);
        return name switch
        {
            "ID" => Guid.TryParse(value, out var id) && (Id ?? id) == id ? this with { Id = id } : this with { Nobody = true },
            "USERNAME" => (NormalizedUserName ?? normalized) == normalized ? this with { NormalizedUserName = normalized } : this with { Nobody = true },
            "EXTERNALID" => (ExternalId ?? value) == value ? this with { ExternalId = value } : this with { Nobody = true },
            _ => (NormalizedEmail ?? normalized) == normalized ? this with { NormalizedEmail = normalized } : this with { Nobody = true },
        };
    }

    private static string Read(string value)
    {
        try
        {
            return value[0] == '"' ? JsonSerializer.Deserialize<string>(value)! : value;
        }
        catch (JsonException)
        {
            throw new ScimException(400, "invalidFilter", "The filter contains a value that cannot be read.");
        }
    }
}

/// <summary>What a request says about a person. <see cref="Active"/> is null when it says nothing about that.</summary>
public sealed record ScimPerson(DirectoryPersonValues Values, bool? Active);

/// <summary>
/// Reads people and changes as directories send them. Microsoft Entra ID writes "Replace" and "False", Okta
/// sends an object without a path; what Ruentis does not keep is ignored, so that a directory can send its usual fields.
/// </summary>
public static partial class ScimReader
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User:";
    private const int MaxOperations = 100;

    [GeneratedRegex("""^emails\s*\[(?<which>[^\]]*)\]\s*(?:\.(?<part>\w+))?$""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneAddress();

    /// <summary>A whole person, for POST and PUT.</summary>
    public static ScimPerson ReadPerson(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw ScimException.Syntax("The request must contain a user.");
        }

        return Merge(new ScimPerson(new DirectoryPersonValues(), null), body);
    }

    /// <summary>The changes of a PATCH, applied to what is known.</summary>
    public static ScimPerson ReadChanges(JsonElement body, DirectoryPersonValues current)
    {
        var person = new ScimPerson(current, null);
        foreach (var (op, path, value) in ReadOperations(body, MaxOperations))
        {
            switch (op)
            {
                case "ADD" or "REPLACE" when path.Length == 0:
                    person = Merge(person, value is { ValueKind: JsonValueKind.Object } values ? values : throw ScimException.Value("Without a path, the value must be an object."));
                    break;
                case "ADD" or "REPLACE":
                    person = Set(person, path, value ?? throw ScimException.Value("The operation has no value."));
                    break;
                case "REMOVE" when path.Length == 0:
                    throw new ScimException(400, "noTarget", "Removing needs a path.");
                case "REMOVE":
                    person = Set(person, path, null);
                    break;
            }
        }

        return person;
    }

    /// <summary>The operations of a PATCH: ADD, REPLACE or REMOVE, the path (empty if there is none) and the value.</summary>
    internal static IEnumerable<(string Op, string Path, JsonElement? Value)> ReadOperations(JsonElement body, int max)
    {
        var operations = body.ValueKind == JsonValueKind.Object ? Get(body, "Operations") : null;
        if (operations is not { ValueKind: JsonValueKind.Array } list || list.GetArrayLength() is var length && (length == 0 || length > max))
        {
            throw ScimException.Syntax($"The request must contain 1 to {max} operations.");
        }

        foreach (var operation in list.EnumerateArray())
        {
            if (operation.ValueKind != JsonValueKind.Object)
            {
                throw ScimException.Syntax("An operation must be an object.");
            }

            var op = (Get(operation, "op") is { ValueKind: JsonValueKind.String } name ? name.GetString()! : string.Empty).ToUpperInvariant();
            if (op is not ("ADD" or "REPLACE" or "REMOVE"))
            {
                throw ScimException.Syntax("Operations are add, replace and remove.");
            }

            yield return (op, Get(operation, "path") is { ValueKind: JsonValueKind.String } p ? p.GetString()!.Trim() : string.Empty, Get(operation, "value"));
        }
    }

    private static ScimPerson Merge(ScimPerson person, JsonElement values)
    {
        foreach (var property in values.EnumerateObject())
        {
            person = Set(person, property.Name, property.Value);
        }

        return person;
    }

    private static ScimPerson Set(ScimPerson person, string path, JsonElement? value)
    {
        if (path.StartsWith(UserSchema, StringComparison.OrdinalIgnoreCase))
        {
            path = path[UserSchema.Length..];
        }

        var values = person.Values;
        switch (path.ToUpperInvariant())
        {
            case "USERNAME":
                return person with { Values = values with { UserName = Text(value) } };
            case "EXTERNALID":
                return person with { Values = values with { ExternalId = Text(value) } };
            case "DISPLAYNAME":
                return person with { Values = values with { DisplayName = Text(value) } };
            case "NAME.FORMATTED":
                return person with { Values = values with { FormattedName = Text(value) } };
            case "NAME.GIVENNAME":
                return person with { Values = values with { GivenName = Text(value) } };
            case "NAME.FAMILYNAME":
                return person with { Values = values with { FamilyName = Text(value) } };
            case "NAME" when IsNothing(value):
                return person with { Values = values with { FormattedName = null, GivenName = null, FamilyName = null } };
            case "NAME":
                return value is { ValueKind: JsonValueKind.Object } name
                    ? name.EnumerateObject().Aggregate(person, (known, part) => Set(known, "name." + part.Name, part.Value))
                    : throw ScimException.Value("name must be an object.");
            case "EMAILS":
                return person with { Values = values with { Email = Address(value) } };
            case "ACTIVE":
                return person with { Active = Flag(value) ?? person.Active };
        }

        // emails[type eq "work"].value: the one address that is kept. Others, such as a private one, are not.
        if (OneAddress().Match(path) is { Success: true } one && one.Groups["which"].Value is var which
            && (which.Contains("work", StringComparison.OrdinalIgnoreCase) || which.Contains("primary", StringComparison.OrdinalIgnoreCase)))
        {
            return one.Groups["part"].Value.ToUpperInvariant() switch
            {
                "VALUE" => person with { Values = values with { Email = Text(value) } },
                "" => person with { Values = values with { Email = Address(value) } },
                _ => person,
            };
        }

        return person;
    }

    /// <summary>The work address, otherwise the main one, otherwise the first.</summary>
    private static string? Address(JsonElement? value)
    {
        if (IsNothing(value))
        {
            return null;
        }

        var entries = value!.Value.ValueKind switch
        {
            JsonValueKind.Array => value.Value.EnumerateArray().ToList(),
            JsonValueKind.Object => [value.Value],
            _ => throw ScimException.Value("emails must be a list."),
        };
        if (entries.Any(e => e.ValueKind != JsonValueKind.Object))
        {
            throw ScimException.Value("An address must be an object.");
        }

        var chosen = entries.Where(e => Get(e, "type") is { ValueKind: JsonValueKind.String } t && string.Equals(t.GetString(), "work", StringComparison.OrdinalIgnoreCase))
            .Concat(entries.Where(e => Get(e, "primary") is { ValueKind: JsonValueKind.True })).Concat(entries).Cast<JsonElement?>().FirstOrDefault();
        return chosen is { } entry ? Text(Get(entry, "value")) : null;
    }

    private static bool IsNothing(JsonElement? value) => value is null or { ValueKind: JsonValueKind.Null };

    internal static string? Text(JsonElement? value) => value switch
    {
        null or { ValueKind: JsonValueKind.Null } => null,
        { ValueKind: JsonValueKind.String } text => text.GetString() is { Length: > 0 } s ? s : null,
        { ValueKind: JsonValueKind.Number } number => number.GetRawText().ToString(CultureInfo.InvariantCulture),
        _ => throw ScimException.Value("A text was expected."),
    };

    private static bool? Flag(JsonElement? value) => value switch
    {
        null or { ValueKind: JsonValueKind.Null } => null,
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.String } text when bool.TryParse(text.GetString(), out var flag) => flag,
        _ => throw ScimException.Value("active must be true or false."),
    };

    internal static JsonElement? Get(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }
}
