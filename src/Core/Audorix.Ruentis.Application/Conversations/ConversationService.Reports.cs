using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Conversations;

/// <summary>Phase 100: what a report about support cases needs. Who may see which case is decided here, every time anew.</summary>
public sealed partial class ConversationService
{
    private const int OpeningMessages = 12;

    /// <summary>The cases the person may read, without tests. <c>CanTag</c>: they may change all of them.</summary>
    internal async Task<(IReadOnlyList<Conversation> Cases, bool CanTag)> ListReadableCasesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var access = await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        var all = (await store.ListWebsiteConversationsAsync(organizationId, null, int.MaxValue, cancellationToken).ConfigureAwait(false)).Where(c => !c.IsTest).ToList();
        if (!access.CanReadAll)
        {
            var mine = await store.ListParticipationsAsync(userId, all.Select(c => c.Id).ToList(), cancellationToken).ConfigureAwait(false);
            all = all.Where(c => access.CanReadParticipating && mine.GetValueOrDefault(c.Id) is { IsActive: true }).ToList();
        }

        return (all, access.CanManageAll);
    }

    /// <summary>What the customer wrote first, without what was deleted.</summary>
    internal async Task<string> ReadOpeningAsync(Conversation supportCase, CancellationToken cancellationToken)
    {
        var first = await store.ListFirstMessagesAsync(supportCase.Id, OpeningMessages, cancellationToken).ConfigureAwait(false);
        return string.Join('\n', first.Where(e => e.ActorUserId == supportCase.CreatedByUserId && !string.IsNullOrWhiteSpace(e.Body)).Select(e => e.Body!.Trim()));
    }

    /// <summary>Adds a tag to many cases at once. Cases that have it, or as many as a case can have, stay as they are.</summary>
    /// <returns>How many cases got it.</returns>
    internal async Task<int> AddSupportTagAsync(Guid userId, Guid organizationId, IReadOnlyCollection<Guid> conversationIds, string tag, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: true, cancellationToken).ConfigureAwait(false);
        var count = 0;
        Conversation? last = null;
        foreach (var id in conversationIds)
        {
            var changed = false;
            await MutateAsync(async () =>
            {
                changed = false;
                if (await store.FindAsync(id, cancellationToken).ConfigureAwait(false) is { } tracked && tracked.OrganizationId == organizationId
                    && tracked.Tags.Count < Conversation.MaxSupportTags && tracked.SetSupportTags([.. tracked.Tags, tag]))
                {
                    changed = true;
                    last = tracked;
                }
            }, cancellationToken).ConfigureAwait(false);
            count += changed ? 1 : 0;
        }

        // The inbox is read anew as a whole, so once is enough.
        if (last is not null)
        {
            await NotifyStaffAsync(last, cancellationToken).ConfigureAwait(false);
        }

        return count;
    }
}
