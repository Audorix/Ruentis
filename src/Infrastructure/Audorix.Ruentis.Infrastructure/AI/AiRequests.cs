using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Audorix.Ruentis.Application.Ai;

namespace Audorix.Ruentis.Infrastructure.AI;

/// <summary>
/// What all requests to providers have in common: the right connection, a time limit, one attempt, and errors that say
/// nothing about the content. Nothing that is sent or received is logged.
/// </summary>
internal static class AiRequests
{
    public static async Task<T> RunAsync<T>(IHttpClientFactory clients, AiTextProvider provider, Func<HttpClient, CancellationToken, Task<T>> ask, CancellationToken cancellationToken)
    {
        using var http = clients.CreateClient(provider.ChosenByOrganization ? AiTextClient.OrganizationClientName : AiTextClient.InstallationClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(provider.Timeout);
        try
        {
            return await ask(http, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AnthropicInvalidDataException or JsonException)
        {
            throw new AiException("ai_response_invalid");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or AnthropicIOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new AiException("ai_provider_unavailable");
        }
    }

    /// <summary>Tokens include those read from or written to the cache. A refused answer is an error; others are not looked at.</summary>
    public static async Task<(Message Message, long Input, long Output)> SendToClaudeAsync(HttpClient http, AiTextProvider provider, MessageCreateParams request, CancellationToken cancellationToken)
    {
        // The key is always given, so the SDK never looks for one in the environment.
        var client = new AnthropicClient(new ClientOptions
        {
            HttpClient = http,
            BaseUrl = provider.Endpoint.AbsoluteUri.TrimEnd('/'),
            ApiKey = provider.Key ?? string.Empty,
            MaxRetries = 0,
            Timeout = provider.Timeout,
        });
        Message message;
        try
        {
            message = await client.Messages.Create(request, cancellationToken).ConfigureAwait(false);
        }
        catch (AnthropicApiException ex)
        {
            throw Refused(ex.StatusCode);
        }

        var input = message.Usage.InputTokens + (message.Usage.CacheReadInputTokens ?? 0) + (message.Usage.CacheCreationInputTokens ?? 0);
        var output = message.Usage.OutputTokens;

        // Another model would only be asked if the organization had agreed to it (ADR-052).
        return message.StopReason == StopReason.Refusal ? throw new AiException("ai_declined", input, output) : (message, input, output);
    }

    /// <summary>Models before the 4.6 generation refuse the setting.</summary>
    public static bool TakesEffort(string model) =>
        !model.Contains("haiku-4", StringComparison.OrdinalIgnoreCase) && !model.Contains("sonnet-4-5", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sends JSON to an address of the OpenAI interface.</summary>
    /// <param name="maxBytes">Of the answer.</param>
    public static async Task<JsonDocument> PostAsync(HttpClient http, AiTextProvider provider, string path, object body, long maxBytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.Endpoint.AbsoluteUri.TrimEnd('/') + path) { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(provider.Key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Key);
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw Refused(response.StatusCode);
        }

        await response.Content.LoadIntoBufferAsync(maxBytes, cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A number of tokens from an answer's <c>usage</c>. Null when the server does not count.</summary>
    public static long? Count(JsonElement answer, string name) =>
        answer.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;

    /// <summary>Three characters for a token is rather too many tokens than too few.</summary>
    public static long Estimate(long characters) => (characters + 2) / 3;

    public static AiException Refused(HttpStatusCode status) => new((int)status switch
    {
        401 or 403 => "ai_key_rejected",
        429 => "ai_rate_limited",
        >= 500 => "ai_provider_unavailable",
        _ => "ai_request_rejected",
    });
}
