using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Identity;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Organizations;
using Audorix.Ruentis.Application.Planning;
using Audorix.Ruentis.Application.Realtime;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Recurring;
using Microsoft.Extensions.Options;

namespace Audorix.Ruentis.Application.Recurring;

/// <summary>Recurring tasks and their history (Phase 174). Steps of a run are conditional updates with the lease token.</summary>
public interface IRecurringTaskStore
{
    void Add(RecurringTask task);

    void Remove(RecurringTask task);

    Task<RecurringTask?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecurringTask>> ListMessagesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Tasks of a module, whose kinds start with <paramref name="kindPrefix"/>, for one organization or for the server.</summary>
    Task<IReadOnlyList<RecurringTask>> ListForModuleAsync(string kindPrefix, Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<RecurringRun>> ListRunsAsync(Guid taskId, CancellationToken cancellationToken);

    /// <summary>The next task that is due, of these kinds only. A group (organization) has one running at a time.</summary>
    Task<RecurringTask?> ClaimAsync(IReadOnlyCollection<string> kinds, long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken);

    /// <summary>
    /// Records the run and sets the next time, unless the task was changed or paused meanwhile: then only the run is recorded.
    /// </summary>
    Task FinishAsync(RecurringTask claimed, Guid leaseToken, RecurringRun run, long? nextTicks, int failures, string? pauseCode, CancellationToken cancellationToken);

    /// <summary>Gives the task back without a result, for example when the server stops.</summary>
    Task ReleaseAsync(Guid id, Guid leaseToken, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <param name="Code">Null when it worked.</param>
/// <param name="Pause">Trying again at the next time makes no sense, for example because the person has left the conversation.</param>
public sealed record RecurringResult(string? Code = null, bool Pause = false);

/// <summary>Does the work of one or more kinds of recurring tasks.</summary>
public interface IRecurringTaskRunner
{
    /// <summary>What it can run right now. Other tasks wait.</summary>
    IReadOnlyCollection<string> Kinds { get; }

    /// <summary>May be called a second time for the same <paramref name="due"/> when a server stopped in the middle.</summary>
    Task<RecurringResult> RunAsync(RecurringTask task, DateTimeOffset due, CancellationToken cancellationToken);
}

/// <summary>Runs what is due (Phase 174, ADR-075). Several servers can do this at the same time.</summary>
public sealed class RecurringTaskRunService(IRecurringTaskStore store, IEnumerable<IRecurringTaskRunner> runners, TimeProvider time)
{
    /// <summary>One run may take this long.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(5);

    /// <summary>After this time without a result, another server may take over.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(7);

    /// <summary>Later than this it is no use any more, except for tasks that ask for it.</summary>
    public static readonly TimeSpan LatestStart = TimeSpan.FromHours(1);

    private readonly List<IRecurringTaskRunner> _runners = runners.ToList();

    public async Task<RecurringTask?> ClaimAsync(Guid leaseToken, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await store.ClaimAsync(_runners.SelectMany(r => r.Kinds).ToList(), now.UtcTicks, (now + Lease).UtcTicks, leaseToken, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The run to record. After a time without the server, only the last of the missed times counts: it runs, or it is skipped.
    /// </summary>
    public async Task<(DateTimeOffset Due, RecurringOutcome Outcome, RecurringResult Result)> RunAsync(RecurringTask task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var now = time.GetUtcNow();
        var due = task.Rule.LatestUntil(now, task.NextRunAtUtc);
        if (now - due > LatestStart && !task.RunWhenMissed)
        {
            return (due, RecurringOutcome.Skipped, new RecurringResult("missed"));
        }

        var runner = _runners.FirstOrDefault(r => r.Kinds.Contains(task.Kind));
        var result = runner is null ? new RecurringResult("module_unavailable") : await runner.RunAsync(task, due, cancellationToken).ConfigureAwait(false);
        return (due, result.Code is null ? RecurringOutcome.Done : RecurringOutcome.Failed, result);
    }

    public async Task FinishAsync(RecurringTask task, Guid leaseToken, DateTimeOffset due, RecurringOutcome outcome, RecurringResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(result);
        var now = time.GetUtcNow();
        var next = task.Rule.NextAfter(now);
        var failures = outcome switch { RecurringOutcome.Failed => task.Failures + 1, RecurringOutcome.Done => 0, _ => task.Failures };
        var pause = next is null ? "time_zone_invalid"
            : outcome == RecurringOutcome.Failed && (result.Pause || failures >= RecurringTask.FailuresUntilPause) ? result.Code
            : null;
        await store.FinishAsync(task, leaseToken, new RecurringRun(Guid.CreateVersion7(now), task.Id, due.UtcTicks, now.UtcTicks, outcome, result.Code),
            next?.UtcTicks, failures, pause, cancellationToken).ConfigureAwait(false);
    }

    public Task ReleaseAsync(Guid id, Guid leaseToken) => store.ReleaseAsync(id, leaseToken, CancellationToken.None);
}

public sealed record RecurringMessageView(RecurringTask Task, Conversation? Conversation, RecurringRun? LastRun);

/// <summary>Messages that repeat: the author's list, and sending one through the normal way when it is due.</summary>
public sealed class RecurringMessageService(
    IRecurringTaskStore store,
    IConversationStore conversationStore,
    ConversationService conversations,
    MessagingService messaging,
    OrganizationService organizations,
    IUserAccountManager accounts,
    IRealtimePublisher publisher,
    TimeProvider time,
    IOptionsSnapshot<MessagingSettings> messagingSettings) : IRecurringTaskRunner
{
    /// <summary>For one organization. Members have it until a role of the organization decides; guests never.</summary>
    public const string PermissionKey = "messages.recurring";

    public IReadOnlyCollection<string> Kinds { get; } = [RecurringTask.Message];

    public async Task<RecurringMessageView> CreateAsync(Guid userId, Guid conversationId, string? body, IReadOnlyList<Guid>? mentionUserIds, RecurrenceRule rule, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        ConversationService.RequireNotArchived(conversation);
        if (conversation.Type == ConversationType.Website || me.IsGuest || me.IsVisitor || !await IsAllowedAsync(userId, conversation, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException("recurring_not_allowed");
        }

        if ((await store.ListMessagesAsync(userId, cancellationToken).ConfigureAwait(false)).Count >= RecurringTask.MaxMessagesPerUser)
        {
            throw new ConflictException("too_many_recurring");
        }

        var task = RecurringTask.ForMessage(Guid.CreateVersion7(time.GetUtcNow()), userId, conversationId, conversation.OrganizationId, Normalize(body), mentionUserIds ?? [], rule, time.GetUtcNow());
        store.Add(task);
        await SaveAsync(userId, cancellationToken).ConfigureAwait(false);
        return new RecurringMessageView(task, conversation, null);
    }

    /// <summary>The next to be sent first, paused ones last.</summary>
    public async Task<IReadOnlyList<RecurringMessageView>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var views = new List<RecurringMessageView>();
        foreach (var task in (await store.ListMessagesAsync(userId, cancellationToken).ConfigureAwait(false)).OrderBy(t => t.IsPaused).ThenBy(t => t.NextRunTicks))
        {
            views.Add(await ViewAsync(task, cancellationToken).ConfigureAwait(false));
        }

        return views;
    }

    public async Task<RecurringMessageView> UpdateAsync(Guid userId, Guid id, string? body, RecurrenceRule rule, CancellationToken cancellationToken)
    {
        var task = await RequireOwnAsync(userId, id, cancellationToken).ConfigureAwait(false);
        task.Change(Normalize(body), task.MentionedUserIds, rule, time.GetUtcNow());
        await SaveAsync(userId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(task, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RecurringMessageView> SetPausedAsync(Guid userId, Guid id, bool paused, CancellationToken cancellationToken)
    {
        var task = await RequireOwnAsync(userId, id, cancellationToken).ConfigureAwait(false);
        if (paused)
        {
            task.Pause();
        }
        else if (task.IsPaused)
        {
            task.Resume(time.GetUtcNow());
        }

        await SaveAsync(userId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(task, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        store.Remove(await RequireOwnAsync(userId, id, cancellationToken).ConfigureAwait(false));
        await SaveAsync(userId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RecurringRun>> ListRunsAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        await store.ListRunsAsync((await RequireOwnAsync(userId, id, cancellationToken).ConfigureAwait(false)).Id, cancellationToken).ConfigureAwait(false);

    /// <summary>Sends it as its author, with all rules as if they wrote it now.</summary>
    public async Task<RecurringResult> RunAsync(RecurringTask task, DateTimeOffset due, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var userId = task.UserId!.Value;
        try
        {
            if (await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is not { DisabledAtUtc: null })
            {
                return new RecurringResult("recurring_account_disabled", Pause: true);
            }

            var (conversation, _) = await conversations.RequireAccessAsync(userId, task.ConversationId!.Value, cancellationToken).ConfigureAwait(false);
            if (!await IsAllowedAsync(userId, conversation, cancellationToken).ConfigureAwait(false))
            {
                return new RecurringResult("recurring_not_allowed", Pause: true);
            }

            // The same id when it is tried again, so it is never posted twice.
            await messaging.SendAsync(userId, conversation.Id, $"recurring:{task.Id:N}:{due.ToUnixTimeSeconds()}", task.Data, null, cancellationToken,
                mentionUserIds: task.MentionedUserIds).ConfigureAwait(false);
            return new RecurringResult();
        }
        catch (ApplicationRuleException ex)
        {
            return new RecurringResult(ex.Code, Pause: ex is ResourceNotFoundException or ForbiddenException);
        }
        catch (DomainRuleException ex)
        {
            return new RecurringResult(ex.Code);
        }
    }

    /// <summary>Tells the author's open apps to refresh their list.</summary>
    public Task ChangedAsync(Guid userId, CancellationToken cancellationToken) =>
        publisher.PublishToUsersAsync([userId], new PlanningChanged("recurring"), cancellationToken);

    private async Task<bool> IsAllowedAsync(Guid userId, Conversation conversation, CancellationToken cancellationToken) =>
        conversation.OrganizationId is not { } organizationId
        || await organizations.HasMemberPermissionAsync(userId, organizationId, PermissionKey, cancellationToken).ConfigureAwait(false);

    private string Normalize(string? body) => ConversationEvent.NormalizeBody(body, messagingSettings.Value.MaxLength, allowEmpty: false);

    private async Task SaveAsync(Guid userId, CancellationToken cancellationToken)
    {
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await ChangedAsync(userId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RecurringMessageView> ViewAsync(RecurringTask task, CancellationToken cancellationToken) => new(
        task,
        await conversationStore.FindAsync(task.ConversationId!.Value, cancellationToken).ConfigureAwait(false),
        await store.ListRunsAsync(task.Id, cancellationToken).ConfigureAwait(false) is [var last, ..] ? last : null);

    private async Task<RecurringTask> RequireOwnAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        await store.FindAsync(id, cancellationToken).ConfigureAwait(false) is { Kind: RecurringTask.Message } task && task.UserId == userId
            ? task
            : throw new ResourceNotFoundException("recurring_not_found");
}
