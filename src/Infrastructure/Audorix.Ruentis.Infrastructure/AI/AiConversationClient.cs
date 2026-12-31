using System.Security.Cryptography;
using System.Text.Json;
using Anthropic.Models.Messages;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Infrastructure.AI;

/// <summary>Conversations with tools and answers of a fixed form (Phase 175), with the same providers as <see cref="AiTextClient"/>.</summary>
internal sealed class AiConversationClient(IHttpClientFactory clients) : IAiConversationClient
{
    private static readonly JsonElement NoInput = JsonElement.Parse("{}");

    public Task<AiReply> AskAsync(AiTextProvider provider, AiConversation conversation, CancellationToken cancellationToken) =>
        AiRequests.RunAsync(clients, provider, (http, ct) => provider.Provider == AiProviderKinds.Anthropic
            ? AskClaudeAsync(http, provider, conversation, ct)
            : AskOpenAiCompatibleAsync(http, provider, conversation, ct), cancellationToken);

    // ---- Claude ----

    /// <param name="Made">For which conversation, provider and key: Claude refuses its thinking anywhere else.</param>
    private sealed record ClaudeState(string Made, IReadOnlyList<JsonElement> Content);

    private static async Task<AiReply> AskClaudeAsync(HttpClient http, AiTextProvider provider, AiConversation conversation, CancellationToken cancellationToken)
    {
        using var made = new Fingerprint(provider, conversation);
        var messages = new List<MessageParam>();
        foreach (var message in conversation.Messages)
        {
            messages.Add(ToClaude(message, made.Current()));
            made.Add(message);
        }

        var request = new MessageCreateParams
        {
            Model = provider.Model,
            MaxTokens = provider.MaxOutputTokens,
            System = conversation.Instructions,
            Messages = messages,
        };
        if (conversation.Tools.Count > 0)
        {
            request = request with
            {
                Tools = conversation.Tools.Select(t => (ToolUnion)new Tool
                {
                    Name = t.Name,
                    Description = t.Description,
                    InputSchema = InputSchema.FromRawUnchecked(Members(t.InputSchema)),
                }).ToList(),
            };
        }

        if (conversation.Tools.Count > 0 || messages.Count > 1)
        {
            // The same beginning is sent again and again; read from the cache it costs a fraction.
            request = request with { CacheControl = new CacheControlEphemeral() };
        }

        var output = new OutputConfig();
        if (AiRequests.TakesEffort(provider.Model))
        {
            output = output with { Effort = Effort.Medium };
        }

        if (conversation.AnswerSchema is { } schema)
        {
            output = output with { Format = new JsonOutputFormat { Schema = Members(schema) } };
        }

        var (answer, inputTokens, outputTokens) = await AiRequests.SendToClaudeAsync(http, provider, request with { OutputConfig = output }, cancellationToken).ConfigureAwait(false);
        var blocks = answer.Content.Select(block => block.Value).ToList();
        var calls = blocks.OfType<ToolUseBlock>().Select(use => ToCall(conversation, use.ID, use.Name, JsonSerializer.SerializeToElement(use.Input))).ToList();

        // Calls of an answer that was cut off can look complete. Only this reason says that they are.
        if (answer.StopReason != (calls.Count > 0 ? StopReason.ToolUse : StopReason.EndTurn))
        {
            throw new AiException("ai_response_invalid", inputTokens, outputTokens);
        }

        var texts = blocks.OfType<TextBlock>().Select(block => block.Text).ToList();
        var text = (calls.Count == 0 && conversation.AnswerSchema is not null ? texts.LastOrDefault() ?? string.Empty : string.Concat(texts)).Trim();
        var state = JsonSerializer.Serialize(new ClaudeState(made.Current(), answer.Content.Select(block => block.Json).ToList()));
        return ToReply(conversation, text, calls, state, inputTokens, outputTokens);
    }

    private static MessageParam ToClaude(AiMessage message, string made)
    {
        switch (message.Role)
        {
            case AiRole.User:
                return new UserMessageParam { Content = message.Text };
            case AiRole.ToolResults:
                return new UserMessageParam
                {
                    Content = message.Results.Select(r => (ContentBlockParam)new ToolResultBlockParam { ToolUseID = ClaudeId(r.CallId), Content = r.Text, IsError = r.IsError }).ToList(),
                };
        }

        if (ReadState(message.State) is { } state && state.Made == made)
        {
            return new AssistantMessageParam { Content = state.Content.Select(block => new ContentBlockParam(block)).ToList() };
        }

        var content = new List<ContentBlockParam>();
        if (!string.IsNullOrWhiteSpace(message.Text))
        {
            content.Add(new TextBlockParam { Text = message.Text.TrimEnd() });
        }

        content.AddRange(message.Calls.Select(c => (ContentBlockParam)new ToolUseBlockParam { ID = ClaudeId(c.Id), Name = c.Name, Input = Members(c.Input) }));
        return new AssistantMessageParam { Content = content };
    }

    private static ClaudeState? ReadState(string? state)
    {
        try
        {
            return state is null ? null : JsonSerializer.Deserialize<ClaudeState>(state) is { Made: not null, Content.Count: > 0 } read ? read : null;
        }
        catch (JsonException)
        {
            return null; // From another provider.
        }
    }

    /// <summary>Other providers use characters in their ids that Claude refuses.</summary>
    private static string ClaudeId(string id) => string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_'));

    private static Dictionary<string, JsonElement> Members(JsonElement value) => value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);

    /// <summary>
    /// Changes with everything Claude compares before it accepts its earlier thinking: the instructions, the tools and all
    /// messages before. Also with the model and the key, because its thinking belongs to one of each.
    /// </summary>
    private sealed class Fingerprint : IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public Fingerprint(AiTextProvider provider, AiConversation conversation) =>
            Append(new { provider.Endpoint.AbsoluteUri, provider.Model, provider.Key, conversation.Instructions, conversation.Tools });

        public void Add(AiMessage message) => Append(message);

        public string Current() => Convert.ToHexString(_hash.GetCurrentHash().AsSpan(0, 16));

        public void Dispose() => _hash.Dispose();

        private void Append<T>(T value) => _hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(value));
    }

    // ---- The OpenAI chat interface ----

    private static async Task<AiReply> AskOpenAiCompatibleAsync(HttpClient http, AiTextProvider provider, AiConversation conversation, CancellationToken cancellationToken)
    {
        var request = new Dictionary<string, object>
        {
            ["model"] = provider.Model,
            ["max_tokens"] = provider.MaxOutputTokens,
            ["messages"] = conversation.Messages.SelectMany(ToOpenAi).Prepend(new { role = "system", content = conversation.Instructions }).ToList(),
        };
        if (conversation.Tools.Count > 0)
        {
            request["tools"] = conversation.Tools.Select(t => new { type = "function", function = new { name = t.Name, description = t.Description, parameters = t.InputSchema } }).ToList();
        }

        if (conversation.AnswerSchema is { } schema)
        {
            request["response_format"] = new { type = "json_schema", json_schema = new { name = "answer", strict = true, schema } };
        }

        using var body = await AiRequests.PostAsync(http, provider, "/chat/completions", request, AiTextClient.MaxAnswerBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            var choice = body.RootElement.GetProperty("choices")[0];
            var message = choice.GetProperty("message");
            var text = message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String ? content.GetString()!.Trim() : string.Empty;
            var calls = message.TryGetProperty("tool_calls", out var asked) && asked.ValueKind == JsonValueKind.Array
                ? asked.EnumerateArray().Select((call, i) => ReadCall(conversation, call, i)).ToList() : [];
            var input = AiRequests.Count(body.RootElement, "prompt_tokens") ?? AiRequests.Estimate(conversation.Length);
            var output = AiRequests.Count(body.RootElement, "completion_tokens") ?? AiRequests.Estimate(message.GetRawText().Length);
            AiTextClient.RequireFinished(choice, input, output);
            return ToReply(conversation, text, calls, null, input, output);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new AiException("ai_response_invalid");
        }
    }

    private static IEnumerable<object> ToOpenAi(AiMessage message) => message.Role switch
    {
        AiRole.User => [new { role = "user", content = message.Text }],
        AiRole.ToolResults => message.Results.Select(r => new { role = "tool", tool_call_id = r.CallId, content = r.IsError ? "Error: " + r.Text : r.Text }),
        _ when message.Calls.Count == 0 => [new { role = "assistant", content = message.Text }],
        _ => [new
        {
            role = "assistant",
            content = message.Text,
            tool_calls = message.Calls.Select(c => new { id = c.Id, type = "function", function = new { name = c.Name, arguments = c.Input.GetRawText() } }),
        }],
    };

    private static AiToolCall ReadCall(AiConversation conversation, JsonElement call, int position)
    {
        var function = call.GetProperty("function");
        var name = function.GetProperty("name").GetString() ?? string.Empty;
        var id = call.TryGetProperty("id", out var given) && given.ValueKind == JsonValueKind.String && given.GetString() is { Length: > 0 } known
            ? known : $"call_{Guid.NewGuid():N}_{position}";
        JsonElement? input = null;
        if (function.TryGetProperty("arguments", out var arguments))
        {
            try
            {
                // A text with JSON in it. Some servers send the object itself.
                input = arguments.ValueKind == JsonValueKind.String ? arguments.GetString() is { Length: > 0 } text ? JsonElement.Parse(text) : NoInput : arguments.Clone();
            }
            catch (JsonException)
            {
            }
        }

        return ToCall(conversation, id, name, input ?? default);
    }

    // ---- Both ----

    private static AiToolCall ToCall(AiConversation conversation, string id, string name, JsonElement input)
    {
        var tool = conversation.Tools.FirstOrDefault(t => t.Name == name);
        var isObject = input.ValueKind == JsonValueKind.Object;
        return new AiToolCall(id, name, isObject ? input : NoInput,
            tool is null ? "There is no tool with this name."
            : !isObject ? "The input is not a JSON object."
            : !AiSchema.Matches(tool.InputSchema, input) ? "The input does not match the schema of the tool."
            : null);
    }

    private static AiReply ToReply(AiConversation conversation, string text, List<AiToolCall> calls, string? state, long inputTokens, long outputTokens)
    {
        JsonElement? answer = null;
        if (calls.Count == 0 && (text.Length == 0 || (conversation.AnswerSchema is { } schema && (answer = ReadAnswer(schema, text)) is null)))
        {
            throw new AiException("ai_response_invalid", inputTokens, outputTokens);
        }

        return new AiReply(new AiMessage(AiRole.Assistant, text, calls, [], state), answer, inputTokens, outputTokens);
    }

    /// <summary>Null when it does not match. Smaller models put JSON into a code block.</summary>
    private static JsonElement? ReadAnswer(JsonElement schema, string text)
    {
        if (text.StartsWith("```", StringComparison.Ordinal) && text.EndsWith("```", StringComparison.Ordinal) && text.IndexOf('\n', StringComparison.Ordinal) is > 0 and var start && start < text.Length - 3)
        {
            text = text[start..^3];
        }

        try
        {
            return JsonElement.Parse(text) is var answer && AiSchema.Matches(schema, answer) ? answer : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
