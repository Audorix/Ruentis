using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Modules;

namespace Audorix.Ruentis.Api.Modules;

/// <summary>The website assistants of modules that work (Phase 176, ADR-077).</summary>
internal sealed class ModuleWebsiteAssistants(ModuleCatalog catalog, IServiceScopeFactory scopes, ILogger<ModuleWebsiteAssistants> logger) : IWebsiteAssistants
{
    public IReadOnlyList<WebsiteAssistantInfo> List() =>
        Ready().Select(m => new WebsiteAssistantInfo(m.Id, m.Name, ModuleRules.Text(m.WebsiteAssistant!.Description))).ToList();

    public async Task<WebsiteAssistantReply> AskAsync(string id, WebsiteAssistantQuestion question, CancellationToken cancellationToken)
    {
        await Task.Yield(); // A module that never waits must not hold up the caller.
        var handler = Ready().First(m => m.Id == id).WebsiteAssistant!.Handler;
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var instance = (IModuleWebsiteAssistant)ActivatorUtilities.CreateInstance(scope.ServiceProvider, handler);
            try
            {
                var reply = await instance.AnswerAsync(new ModuleWebsiteQuestion(
                    question.OrganizationId, question.WidgetId, question.ConversationId, question.Language, question.IsTest,
                    new ModuleWebsiteVisitor(question.ExternalSubject, question.Details.ToDictionary(d => d.Name, d => d.Value, StringComparer.Ordinal)),
                    question.Messages.Select(m => new ModuleWebsiteMessage(m.FromVisitor, m.Text)).ToList()), cancellationToken).ConfigureAwait(false);
                return new WebsiteAssistantReply(reply.Text, reply.ToPeople);
            }
            finally
            {
                switch (instance)
                {
                    case IAsyncDisposable disposable: await disposable.DisposeAsync().ConfigureAwait(false); break;
                    case IDisposable disposable: disposable.Dispose(); break;
                }
            }
        }
    }

    public void ReportFailure(string id, Guid conversationId, string problem, string? stack) =>
        logger.LogError("The website assistant of the module {Module} did not answer in the conversation {ConversationId}: {Problem}. People answer now. {Stack}", id, conversationId, problem, stack ?? string.Empty);

    private IEnumerable<InstalledModule> Ready() => catalog.Working.Where(m => m is { State: ModuleState.Running, WebsiteAssistant: not null });
}
