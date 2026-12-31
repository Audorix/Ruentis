using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>AI for modules (Phase 175, ADR-076): the organization's switch, provider and limit, and nothing around them.</summary>
internal sealed class ModuleAi<TModule>(ModuleCatalog catalog, AiService ai) : IModuleAi<TModule>
    where TModule : RuentisModule
{
    private readonly InstalledModule _module = catalog.Find(typeof(TModule));

    public async Task<ModuleAiStatus> FindAsync(Guid organizationId, ModuleAiFunction needed, CancellationToken cancellationToken)
    {
        var found = await ai.FindAsync(organizationId, Require(needed), cancellationToken).ConfigureAwait(false);
        return new(found.Reason, found is { Reason: null, Provider: { } provider } && !AiAddress.IsLocal(provider.Endpoint) ? provider.Endpoint.Host : null);
    }

    public async Task<ModuleAiReply> AskAsync(Guid organizationId, ModuleAiRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require(ModuleAiFunction.Assistants);
        var conversation = new AiConversation(request.Instructions,
            request.Messages.Select(m => new AiMessage((AiRole)m.Role, m.Text, (m.ToolCalls ?? []).Select(c => new AiToolCall(c.Id, c.Name, c.Input, c.Problem)).ToList(),
                (m.ToolResults ?? []).Select(r => new AiToolResult(r.CallId, r.Text, r.IsError)).ToList(), m.State)).ToList(),
            (request.Tools ?? []).Select(t => new AiTool(t.Name, t.Description, t.InputSchema)).ToList(), request.AnswerSchema);
        var reply = await RunAsync(() => ai.AskAsync(organizationId, conversation, cancellationToken)).ConfigureAwait(false);
        var calls = reply.Message.Calls.Select(c => new ModuleAiToolCall(c.Id, c.Name, c.Input, c.Problem)).ToList();
        return new(new ModuleAiMessage(ModuleAiRole.Assistant, reply.Message.Text, calls.Count == 0 ? null : calls, State: reply.Message.State), reply.Answer, reply.InputTokens, reply.OutputTokens);
    }

    public async Task<ModuleAiVectors> EmbedAsync(Guid organizationId, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        Require(ModuleAiFunction.Embeddings);
        var result = await RunAsync(() => ai.EmbedAsync(organizationId, texts, cancellationToken)).ConfigureAwait(false);
        return new(result.Vectors, result.Space);
    }

    /// <summary>What owners were not told, the module cannot do.</summary>
    private AiCapability Require(ModuleAiFunction function) => !_module.AiUses.Any(u => u.Function == function)
        ? throw new InvalidOperationException($"The module {_module.Id} does not name {function} in {nameof(RuentisModule.AiUses)}.")
        : AiFunctions.Capabilities[function];

    private static async Task<T> RunAsync<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (ApplicationRuleException ex) when (ex is ConflictException or DependencyUnavailableException)
        {
            throw new ModuleAiException(ex.Code, ex);
        }
    }
}

internal static class AiFunctions
{
    public static readonly IReadOnlyDictionary<ModuleAiFunction, AiCapability> Capabilities = new Dictionary<ModuleAiFunction, AiCapability>
    {
        [ModuleAiFunction.Assistants] = AiCapability.Assistants,
        [ModuleAiFunction.Embeddings] = AiCapability.Embeddings,
    };

    /// <summary>Null for what the server uses itself.</summary>
    public static ModuleAiFunction? Of(AiCapability capability) => Capabilities.Where(c => c.Value == capability).Select(c => (ModuleAiFunction?)c.Key).FirstOrDefault();
}
