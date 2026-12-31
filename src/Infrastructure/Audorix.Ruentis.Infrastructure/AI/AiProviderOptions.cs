using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Infrastructure.AI;

/// <summary>The installation's provider for one AI function (Phase 175).</summary>
public abstract class AiProviderOptions
{
    public string Provider { get; set; } = "None";

    /// <summary>Not needed for Claude.</summary>
    public string Endpoint { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>Self-hosted servers often have none.</summary>
    public string ApiKey { get; set; } = string.Empty;

    protected abstract string Section { get; }

    protected abstract AiCapability Capability { get; }

    /// <summary>Null when switched off, or not complete.</summary>
    public AiTextProvider? ToProvider() => Provider == "None" || FindErrors().Count > 0 ? null
        : AiService.Create(Capability, Provider, new Uri(Endpoint.Length == 0 ? AiService.AnthropicEndpoint : Endpoint), Model, ApiKey, chosenByOrganization: false);

    public static AiTextProvider? Find<T>(IConfiguration configuration)
        where T : AiProviderOptions, new()
    {
        var options = new T();
        configuration.GetSection(options.Section).Bind(options);
        return options.ToProvider();
    }

    internal IReadOnlyList<string> FindErrors()
    {
        if (Provider == "None")
        {
            return [];
        }

        var errors = new List<string>();
        var claude = Provider == AiProviderKinds.Anthropic;
        var known = Capability == AiCapability.Embeddings ? [AiProviderKinds.OpenAiCompatible, AiProviderKinds.Ollama] : new[] { AiProviderKinds.OpenAiCompatible, AiProviderKinds.Ollama, AiProviderKinds.Anthropic };
        if (!known.Contains(Provider, StringComparer.Ordinal))
        {
            errors.Add($"{Section}:Provider must be None, {string.Join(", ", known)}.");
        }

        if (!(claude && Endpoint.Length == 0) && (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https")))
        {
            errors.Add($"{Section}:Endpoint must be an absolute HTTP or HTTPS base URL.");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            errors.Add($"{Section}:Model is required when a provider is chosen.");
        }

        if (claude && string.IsNullOrWhiteSpace(ApiKey))
        {
            errors.Add($"{Section}:ApiKey is required for Anthropic.");
        }

        return errors;
    }
}

public sealed class AiAssistantOptions : AiProviderOptions
{
    public const string SectionName = "AI:Assistants";

    protected override string Section => SectionName;

    protected override AiCapability Capability => AiCapability.Assistants;
}

public sealed class AiEmbeddingOptions : AiProviderOptions
{
    public const string SectionName = "AI:Embeddings";

    protected override string Section => SectionName;

    protected override AiCapability Capability => AiCapability.Embeddings;
}

public sealed class AiProviderOptionsValidator<T> : IValidateOptions<T>
    where T : AiProviderOptions
{
    public ValidateOptionsResult Validate(string? name, T options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.FindErrors() is { Count: > 0 } errors ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }
}
