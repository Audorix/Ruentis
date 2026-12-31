using System.Text.Json;
using System.Text.RegularExpressions;

namespace Audorix.Ruentis.Application.Ai;

public enum AiRole
{
    User,
    Assistant,

    /// <summary>What the tools answered that the assistant asked for.</summary>
    ToolResults,
}

/// <param name="Input">An object. Empty when the provider sent something else.</param>
/// <param name="Problem">Why the tool must not be used with this input, in words for the model. Null when it matches the schema.</param>
public sealed record AiToolCall(string Id, string Name, JsonElement Input, string? Problem);

public sealed record AiToolResult(string CallId, string Text, bool IsError);

/// <param name="State">
/// What the provider wants back unchanged with its own answer, such as Claude's thinking. It is only sent to the same provider
/// in the same conversation; otherwise the message goes without it.
/// </param>
public sealed record AiMessage(AiRole Role, string Text, IReadOnlyList<AiToolCall> Calls, IReadOnlyList<AiToolResult> Results, string? State)
{
    public static AiMessage User(string text) => new(AiRole.User, text, [], [], null);
}

/// <param name="InputSchema">See <see cref="AiSchema"/>.</param>
public sealed record AiTool(string Name, string Description, JsonElement InputSchema);

/// <summary>Everything a provider gets for its next answer: providers remember nothing (Phase 175, ADR-076).</summary>
/// <param name="AnswerSchema">The answer has to be JSON of this form. See <see cref="AiSchema"/>.</param>
public sealed partial record AiConversation(string Instructions, IReadOnlyList<AiMessage> Messages, IReadOnlyList<AiTool> Tools, JsonElement? AnswerSchema)
{
    /// <summary>All texts together, in characters.</summary>
    public const int MaxLength = 500_000;
    public const int MaxMessages = 1000;
    public const int MaxTools = 64;

    /// <summary>A small question with a form for the answer, to see whether a provider works.</summary>
    public static AiConversation Probe { get; } = new("You check a connection.", [AiMessage.User("Set ready to true.")], [],
        JsonElement.Parse("""{"type":"object","properties":{"ready":{"type":"boolean"}},"required":["ready"],"additionalProperties":false}"""));

    [GeneratedRegex("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ToolName();

    public long Length => Instructions.Length
        + Messages.Sum(m => (long)m.Text.Length + m.Calls.Sum(c => (long)c.Name.Length + c.Input.GetRawText().Length) + m.Results.Sum(r => (long)r.Text.Length))
        + Tools.Sum(t => (long)t.Name.Length + t.Description.Length + t.InputSchema.GetRawText().Length)
        + (AnswerSchema?.GetRawText().Length ?? 0);

    /// <summary>The first mistake that every provider would refuse, or null.</summary>
    public string? FindMistake()
    {
        if (string.IsNullOrWhiteSpace(Instructions))
        {
            return "Instructions are missing.";
        }

        if (Tools.Count > MaxTools || Tools.GroupBy(t => t.Name, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            return $"There can be {MaxTools} tools, each with its own name.";
        }

        foreach (var tool in Tools)
        {
            if (!ToolName().IsMatch(tool.Name) || string.IsNullOrWhiteSpace(tool.Description))
            {
                return $"The tool '{tool.Name}' needs a name of letters, digits, '_' or '-', and a description.";
            }

            if (AiSchema.FindMistake(tool.InputSchema, allRequired: false) is { } mistake)
            {
                return $"The input of the tool '{tool.Name}': {mistake}";
            }
        }

        if (AnswerSchema is { } answer && AiSchema.FindMistake(answer, allRequired: true) is { } wrong)
        {
            return $"The answer: {wrong}";
        }

        return FindMessageMistake() ?? (Length > MaxLength ? $"All texts together have more than {MaxLength} characters." : null);
    }

    private string? FindMessageMistake()
    {
        if (Messages.Count is 0 or > MaxMessages || Messages[0].Role != AiRole.User || Messages[^1].Role == AiRole.Assistant)
        {
            return $"A conversation has up to {MaxMessages} messages, starts with a person and does not end with the assistant.";
        }

        for (var i = 0; i < Messages.Count; i++)
        {
            var message = Messages[i];
            var asked = i > 0 ? Messages[i - 1].Calls : [];
            if (message.Role == AiRole.ToolResults
                ? message.Results.Count == 0 || !message.Results.Select(r => r.CallId).Order(StringComparer.Ordinal).SequenceEqual(asked.Select(c => c.Id).Order(StringComparer.Ordinal))
                : asked.Count > 0)
            {
                return "After an answer that asks for tools comes one message with a result for each call.";
            }

            if ((message.Role != AiRole.Assistant && message.Calls.Count > 0) || (message.Role != AiRole.ToolResults && message.Results.Count > 0)
                || (string.IsNullOrWhiteSpace(message.Text) && message.Calls.Count == 0 && message.Results.Count == 0))
            {
                return "A message is empty, or has something that belongs into another one.";
            }
        }

        return null;
    }
}

/// <param name="Answer">For a conversation with an answer schema: the answer, checked against it. Null while tools are asked for.</param>
public sealed record AiReply(AiMessage Message, JsonElement? Answer, long InputTokens, long OutputTokens);

public interface IAiConversationClient
{
    /// <summary>One answer. Tools are asked for, never used here.</summary>
    /// <exception cref="AiException">The provider could not be used, or its answer cannot.</exception>
    Task<AiReply> AskAsync(AiTextProvider provider, AiConversation conversation, CancellationToken cancellationToken);
}

/// <param name="Vectors">One for each text, in the same order, all of length 1: their dot product is the similarity.</param>
/// <param name="Space">Only vectors with the same value can be compared. It changes with the provider and the model.</param>
public sealed record AiEmbeddings(IReadOnlyList<float[]> Vectors, string Space, long InputTokens);

/// <summary>Turns texts into numbers that are close when the meaning is.</summary>
public interface IAiEmbeddingClient
{
    public const int MaxTexts = 64;

    /// <summary>In characters. Models take about 8,000 tokens.</summary>
    public const int MaxTextLength = 8000;

    /// <exception cref="AiException">The provider could not be used, or its answer cannot.</exception>
    Task<AiEmbeddings> EmbedAsync(AiTextProvider provider, IReadOnlyList<string> texts, CancellationToken cancellationToken);
}

/// <summary>
/// The part of JSON Schema that providers have in common: <c>type</c>, <c>description</c>, <c>properties</c>, <c>required</c>,
/// <c>additionalProperties: false</c>, <c>items</c> and <c>enum</c>. A value that may be missing has a type such as
/// <c>["string", "null"]</c>.
/// </summary>
public static class AiSchema
{
    private const int MaxDepth = 8;
    private static readonly string[] Types = ["object", "array", "string", "integer", "number", "boolean", "null"];

    /// <param name="allRequired">Answers name every property in <c>required</c>; inputs of tools can leave some out.</param>
    public static string? FindMistake(JsonElement schema, bool allRequired) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "object"
            ? FindMistake(schema, allRequired, 0)
            : "The schema has to be of the type 'object'.";

    private static string? FindMistake(JsonElement schema, bool allRequired, int depth)
    {
        if (depth > MaxDepth || schema.ValueKind != JsonValueKind.Object)
        {
            return $"A schema is an object, with up to {MaxDepth} levels.";
        }

        if (schema.EnumerateObject().Select(p => p.Name).FirstOrDefault(n => n is not ("type" or "description" or "properties" or "required" or "additionalProperties" or "items" or "enum")) is { } unknown)
        {
            return $"'{unknown}' is not supported.";
        }

        var types = TypesOf(schema);
        if (types.Count == 0 || types.Except(Types, StringComparer.Ordinal).Any())
        {
            return "A type is missing or unknown.";
        }

        if (schema.TryGetProperty("enum", out var choices) && (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0))
        {
            return "An enum is a list of values.";
        }

        if (types.Contains("array") && !schema.TryGetProperty("items", out _))
        {
            return "An array needs items.";
        }

        if (schema.TryGetProperty("items", out var items) && FindMistake(items, allRequired, depth + 1) is { } inItems)
        {
            return inItems;
        }

        if (!types.Contains("object"))
        {
            return null;
        }

        if (!schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("additionalProperties", out var more) || more.ValueKind != JsonValueKind.False)
        {
            return "An object needs properties and additionalProperties: false.";
        }

        var names = properties.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var required = RequiredOf(schema);
        if (required is null || !required.All(names.Contains) || (allRequired && required.Distinct(StringComparer.Ordinal).Count() != names.Count))
        {
            return allRequired ? "An object has to name all its properties in required." : "An object has a property in required that it does not have.";
        }

        return properties.EnumerateObject().Select(p => FindMistake(p.Value, allRequired, depth + 1)).FirstOrDefault(m => m is not null);
    }

    /// <summary>Whether a value has the form of a schema without mistakes.</summary>
    public static bool Matches(JsonElement schema, JsonElement value)
    {
        if (!TypesOf(schema).Any(type => IsOf(type, value))
            || (schema.TryGetProperty("enum", out var choices) && !choices.EnumerateArray().Any(c => JsonElement.DeepEquals(c, value))))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var items = schema.GetProperty("items");
            return value.EnumerateArray().All(item => Matches(items, item));
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        var properties = schema.GetProperty("properties");
        return RequiredOf(schema)!.All(name => value.TryGetProperty(name, out _))
            && value.EnumerateObject().All(p => properties.TryGetProperty(p.Name, out var property) && Matches(property, p.Value));
    }

    private static bool IsOf(string type, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => type == "object",
        JsonValueKind.Array => type == "array",
        JsonValueKind.String => type == "string",
        JsonValueKind.True or JsonValueKind.False => type == "boolean",
        JsonValueKind.Null => type == "null",
        JsonValueKind.Number => type == "number" || (type == "integer" && value.TryGetDecimal(out var number) && number == decimal.Truncate(number)),
        _ => false,
    };

    private static List<string> TypesOf(JsonElement schema) => !schema.TryGetProperty("type", out var type) ? []
        : type.ValueKind == JsonValueKind.String ? [type.GetString()!]
        : type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.ValueKind == JsonValueKind.String ? t.GetString()! : string.Empty).ToList()
        : [];

    /// <summary>Null when it is no list of names.</summary>
    private static List<string>? RequiredOf(JsonElement schema) => !schema.TryGetProperty("required", out var required) ? []
        : required.ValueKind == JsonValueKind.Array && required.EnumerateArray().All(r => r.ValueKind == JsonValueKind.String) ? required.EnumerateArray().Select(r => r.GetString()!).ToList()
        : null;
}
