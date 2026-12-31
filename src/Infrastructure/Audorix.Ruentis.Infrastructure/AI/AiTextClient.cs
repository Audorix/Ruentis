using System.Text.Json;
using Anthropic.Models.Messages;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Infrastructure.AI;

/// <summary>
/// Sends one text to a provider (Phase 88): Claude through Anthropic's SDK, everything else through
/// the OpenAI chat interface, which hosted services and self-hosted servers offer. Neither what is
/// sent nor what comes back is logged, and there are no repeated attempts: somebody is waiting.
/// </summary>
internal sealed class AiTextClient(IHttpClientFactory clients) : IAiTextClient
{
    /// <summary>For addresses set by the installation's administrators, who may use their own network.</summary>
    public const string InstallationClientName = "ai";

    /// <summary>For addresses entered by organizations: public ones only.</summary>
    public const string OrganizationClientName = "ai-organization";

    /// <summary>For answers in words.</summary>
    public const long MaxAnswerBytes = 1024 * 1024;

    public Task<AiTextResult> CompleteAsync(AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken) =>
        AiRequests.RunAsync(clients, provider, async (http, ct) =>
        {
            var result = provider.Provider == AiProviderKinds.Anthropic
                ? await AskClaudeAsync(http, provider, instructions, text, ct).ConfigureAwait(false)
                : await AskOpenAiCompatibleAsync(http, provider, instructions, text, ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(result.Text) ? throw new AiException("ai_response_invalid", result.InputTokens, result.OutputTokens) : result;
        }, cancellationToken);

    private static async Task<AiTextResult> AskClaudeAsync(HttpClient http, AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken)
    {
        var request = new MessageCreateParams
        {
            Model = provider.Model,
            MaxTokens = provider.MaxOutputTokens,
            System = instructions,
            Messages = [new UserMessageParam { Content = text }],
        };
        if (AiRequests.TakesEffort(provider.Model))
        {
            request = request with { OutputConfig = new OutputConfig { Effort = Effort.Low } };
        }

        var (message, input, output) = await AiRequests.SendToClaudeAsync(http, provider, request, cancellationToken).ConfigureAwait(false);
        return message.StopReason == StopReason.EndTurn
            ? new AiTextResult(string.Concat(message.Content.Select(block => block.Value).OfType<TextBlock>().Select(block => block.Text)).Trim(), input, output)
            : throw new AiException("ai_response_invalid", input, output);
    }

    private static async Task<AiTextResult> AskOpenAiCompatibleAsync(HttpClient http, AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken)
    {
        using var body = await AiRequests.PostAsync(http, provider, "/chat/completions", new
        {
            model = provider.Model,
            temperature = 0,
            max_tokens = provider.MaxOutputTokens,
            messages = new object[] { new { role = "system", content = instructions }, new { role = "user", content = text } },
        }, MaxAnswerBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            var choice = body.RootElement.GetProperty("choices")[0];
            var answer = choice.GetProperty("message").GetProperty("content").GetString()?.Trim() ?? string.Empty;
            var input = AiRequests.Count(body.RootElement, "prompt_tokens") ?? AiRequests.Estimate(instructions.Length + text.Length);
            var output = AiRequests.Count(body.RootElement, "completion_tokens") ?? AiRequests.Estimate(answer.Length);
            RequireFinished(choice, input, output);
            return new AiTextResult(answer, input, output);
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new AiException("ai_response_invalid");
        }
    }

    /// <summary>An answer that was cut off or withheld is none.</summary>
    internal static void RequireFinished(JsonElement choice, long input, long output)
    {
        if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String && reason.GetString() is "length" or "content_filter")
        {
            throw new AiException(reason.GetString() == "length" ? "ai_response_invalid" : "ai_declined", input, output);
        }
    }
}
