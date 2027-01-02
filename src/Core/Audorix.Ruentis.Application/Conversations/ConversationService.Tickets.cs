using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Conversations;

public sealed partial class ConversationService
{
    /// <summary>A support case the person may read, or change (Phase 86); otherwise like any other case request.</summary>
    public async Task<(Conversation Case, bool CanManage)> RequireCaseAsync(Guid userId, Guid conversationId, bool requireManage, CancellationToken cancellationToken)
    {
        var (conversation, _) = await RequireSupportConversationAsync(userId, conversationId, cancellationToken, requireManage).ConfigureAwait(false);
        if (requireManage)
        {
            return (conversation, true);
        }

        try
        {
            await RequireSupportConversationAsync(userId, conversationId, cancellationToken, requireManage: true).ConfigureAwait(false);
            return (conversation, true);
        }
        catch (ForbiddenException)
        {
            return (conversation, false);
        }
    }

    /// <summary>Those of some cases that the person may read, by id with their number (Phase 103).</summary>
    internal async Task<IReadOnlyDictionary<Guid, long?>> FindReadableCasesAsync(Guid userId, Guid organizationId, IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        return conversationIds.Count == 0
            ? new Dictionary<Guid, long?>()
            : (await ListReadableCasesAsync(userId, organizationId, cancellationToken).ConfigureAwait(false)).Cases.Where(c => conversationIds.Contains(c.Id)).ToDictionary(c => c.Id, c => c.CaseNumber);
    }

    /// <summary>What the customer wrote first.</summary>
    public async Task<string?> FirstCaseMessageAsync(Conversation supportCase, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(supportCase);
        var first = (await store.ListEdgeMessagesAsync([supportCase.Id], newest: false, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(supportCase.Id);
        return first is { IsDeleted: false } && first.ActorUserId == supportCase.CreatedByUserId ? first.Body : null;
    }

    /// <summary>The team reloads the case; the customer is not told.</summary>
    public async Task NotifyCaseChangedAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) is { Type: ConversationType.Website } conversation)
        {
            await NotifyStaffAsync(conversation, cancellationToken).ConfigureAwait(false);
        }
    }
}
