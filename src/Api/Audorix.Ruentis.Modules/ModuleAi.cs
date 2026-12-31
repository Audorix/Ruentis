using System.Text.Json;

namespace Audorix.Ruentis.Modules;

/// <summary>Each has its own switch, provider and monthly limit in every organization, and is off until an owner switches it on.</summary>
public enum ModuleAiFunction
{
    /// <summary>Conversations, answers of a fixed form, and tools: <see cref="IModuleAi{TModule}.AskAsync"/>.</summary>
    Assistants,

    /// <summary>Search by meaning: <see cref="IModuleAi{TModule}.EmbedAsync"/>.</summary>
    Embeddings,
}

/// <param name="Purpose">What for, and what is sent, for example "Summarizes notes. Their text is sent." Owners read it.</param>
public sealed record ModuleAiUse(ModuleAiFunction Function, ModuleText Purpose);

/// <param name="Problem">Null when it can be used; otherwise a code such as <c>ai_off</c> or <c>ai_limit_reached</c>.</param>
/// <param name="Receiver">The server that gets the texts. Null when they stay in the installation's network, or when there is a problem.</param>
public sealed record ModuleAiStatus(string? Problem, string? Receiver);

public enum ModuleAiRole
{
    User,
    Assistant,

    /// <summary>What the tools answered that the assistant asked for.</summary>
    ToolResults,
}

/// <param name="Input">Always an object.</param>
/// <param name="Problem">
/// Why the tool must not be used with this input, in words for the model: send it back as an error. Null when the input matches
/// the schema, which says nothing about whether the person may do this.
/// </param>
public sealed record ModuleAiToolCall(string Id, string Name, JsonElement Input, string? Problem = null);

public sealed record ModuleAiToolResult(string CallId, string Text, bool IsError = false);

/// <summary>One message of a conversation. It can be stored as JSON.</summary>
/// <param name="State">Belongs to an answer. Store it and send it back with it, unchanged.</param>
public sealed record ModuleAiMessage(
    ModuleAiRole Role, string Text, IReadOnlyList<ModuleAiToolCall>? ToolCalls = null, IReadOnlyList<ModuleAiToolResult>? ToolResults = null, string? State = null)
{
    public static ModuleAiMessage FromUser(string text) => new(ModuleAiRole.User, text);

    /// <summary>One result for each call of the answer before.</summary>
    public static ModuleAiMessage FromTools(IReadOnlyList<ModuleAiToolResult> results) => new(ModuleAiRole.ToolResults, string.Empty, ToolResults: results);
}

/// <param name="Name">Letters, digits, underscores or hyphens, up to 64.</param>
/// <param name="Description">What it does and when to use it. The model decides by this text.</param>
/// <param name="InputSchema">See <see cref="ModuleAiRequest"/>.</param>
public sealed record ModuleAiTool(string Name, string Description, JsonElement InputSchema);

/// <summary>
/// Everything the provider gets: it remembers nothing. Schemas may use <c>type</c>, <c>description</c>, <c>properties</c>,
/// <c>required</c>, <c>additionalProperties</c> (always false), <c>items</c> and <c>enum</c>.
/// </summary>
/// <param name="Instructions">Who the assistant is and what it may say. Never a secret: people can talk a model into repeating it.</param>
/// <param name="Messages">From the first one to the newest, which is not an answer. Add to them and change nothing: a changed beginning costs more.</param>
/// <param name="AnswerSchema">The answer has to be JSON of this form. It names all properties in <c>required</c>.</param>
public sealed record ModuleAiRequest(
    string Instructions, IReadOnlyList<ModuleAiMessage> Messages, IReadOnlyList<ModuleAiTool>? Tools = null, JsonElement? AnswerSchema = null);

/// <param name="Message">Add it to the conversation. With <see cref="ModuleAiMessage.ToolCalls"/>, their results come next.</param>
/// <param name="Answer">With an answer schema: the answer, checked against it. Null while the assistant asks for tools.</param>
public sealed record ModuleAiReply(ModuleAiMessage Message, JsonElement? Answer, long InputTokens, long OutputTokens);

/// <param name="Items">One for each text, in the same order. All have the length 1: the sum of the products is the similarity.</param>
/// <param name="Space">
/// Store it with the vectors. Only vectors with the same value can be compared; when it changes, calculate the stored ones again.
/// </param>
public sealed record ModuleAiVectors(IReadOnlyList<float[]> Items, string Space);

/// <summary>
/// AI for a module, by the provider of the organization and within its limit. The module checks first whether the person may do
/// this, and what they may read. The server logs neither questions nor answers.
/// </summary>
/// <exception cref="InvalidOperationException">The function is missing in <see cref="RuentisModule.AiUses"/>.</exception>
public interface IModuleAi<TModule>
    where TModule : RuentisModule
{
    Task<ModuleAiStatus> FindAsync(Guid organizationId, ModuleAiFunction needed, CancellationToken cancellationToken);

    /// <summary>
    /// One answer, which can take up to 4 minutes. The server never uses a tool itself: the module does, or asks a person
    /// first. Set a limit for the number of rounds.
    /// </summary>
    /// <exception cref="ArgumentException">The request has a mistake that every provider would refuse.</exception>
    /// <exception cref="ModuleAiException">It cannot be used now, or the answer cannot.</exception>
    Task<ModuleAiReply> AskAsync(Guid organizationId, ModuleAiRequest request, CancellationToken cancellationToken);

    /// <param name="texts">Up to 64, each up to 8,000 characters.</param>
    /// <exception cref="ArgumentException">There are no texts, too many, or one is empty or too long.</exception>
    /// <exception cref="ModuleAiException">It cannot be used now, or the answer cannot.</exception>
    Task<ModuleAiVectors> EmbedAsync(Guid organizationId, IReadOnlyList<string> texts, CancellationToken cancellationToken);
}

/// <summary>An address that does not catch it answers with the code, as the server's own addresses do.</summary>
/// <param name="code">
/// <c>ai_off</c>, <c>ai_not_offered</c> or <c>ai_limit_reached</c>: an owner has to act. <c>ai_provider_unavailable</c> or
/// <c>ai_rate_limited</c>: try again later. <c>ai_declined</c>: the provider refused to answer. Others: see docs/modules.md.
/// </param>
public sealed class ModuleAiException(string code, Exception? innerException = null) : Exception(code, innerException)
{
    public string Code { get; } = code;
}
