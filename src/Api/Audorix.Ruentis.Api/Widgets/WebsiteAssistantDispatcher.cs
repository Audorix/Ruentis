using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Api.Widgets;

/// <summary>
/// Has assistants answer visitors (Phase 176). It also runs without any module: messages may still
/// wait for one that was removed, and their visitors then get people.
/// </summary>
internal sealed class WebsiteAssistantDispatcher(
    IServiceScopeFactory scopes, IOptionsMonitor<WidgetSettings> settings, TimeProvider time, ILogger<WebsiteAssistantDispatcher> logger) : Hosting.QuietBackgroundService
{
    /// <summary>One slow assistant must not hold up the other visitors.</summary>
    private const int AtTheSameTime = 8;

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        while (true)
        {
            running.RemoveAll(t => t.IsCompleted);
            try
            {
                while (running.Count < AtTheSameTime && await ClaimAsync(stoppingToken).ConfigureAwait(false) is { } claimed)
                {
                    running.Add(AnswerAsync(claimed, stoppingToken));
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                logger.LogDebug("Looking for visitors' messages failed ({ExceptionType}).", ex.GetType().Name);
            }

            try
            {
                await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await Task.WhenAll(running).ConfigureAwait(false); // They give their turn back.
                throw;
            }
        }
    }

    private async Task<AssistantTurn?> ClaimAsync(CancellationToken stoppingToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var now = time.GetUtcNow();
            return await scope.ServiceProvider.GetRequiredService<IAssistantTurnStore>()
                .ClaimAsync(now.UtcTicks, (now + settings.CurrentValue.AssistantTimeLimit + TimeSpan.FromSeconds(30)).UtcTicks, Guid.NewGuid(), stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task AnswerAsync(AssistantTurn turn, CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                await scope.ServiceProvider.GetRequiredService<WebsiteAssistantService>().AnswerAsync(turn, stoppingToken).ConfigureAwait(false);
            }

            await WithTurnsAsync(turns => turns.FinishAsync(turn.ConversationId, turn.LeaseToken!.Value, turn.Sequence, stoppingToken)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!stoppingToken.IsCancellationRequested)
            {
                // Something of the server, for example its database: the turn comes again when the lease ends.
                logger.LogError(ex, "A visitor's message in the conversation {ConversationId} could not be handled. It is tried again.", turn.ConversationId);
                return;
            }

            try
            {
                await WithTurnsAsync(turns => turns.ReleaseAsync(turn.ConversationId, turn.LeaseToken!.Value, CancellationToken.None)).ConfigureAwait(false);
            }
            catch (Exception released) when (released is not OutOfMemoryException)
            {
                logger.LogDebug("The turn was not given back ({ExceptionType}); its lease ends by itself.", released.GetType().Name);
            }
        }
    }

    private async Task WithTurnsAsync(Func<IAssistantTurnStore, Task> action)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            await action(scope.ServiceProvider.GetRequiredService<IAssistantTurnStore>()).ConfigureAwait(false);
        }
    }
}
