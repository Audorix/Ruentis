using Audorix.Ruentis.Application.Widgets;
using Audorix.Ruentis.Domain.Conversations;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Visitors' messages that wait for an assistant (Phase 176).</summary>
internal sealed class EfAssistantTurnStore(RuentisDbContext db) : IAssistantTurnStore
{
    public async Task<AssistantTurn?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = db.AssistantTurns.Where(t => t.LeaseUntilTicks <= nowTicks);
        foreach (var id in await due.OrderBy(t => t.EnqueuedTicks).Select(t => t.ConversationId).Take(5).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            // Another server may have been quicker: the same condition again, in one statement.
            if (await due.Where(t => t.ConversationId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseToken, leaseToken).SetProperty(t => t.LeaseUntilTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1)
            {
                return await db.AssistantTurns.AsNoTracking().FirstOrDefaultAsync(t => t.ConversationId == id && t.LeaseToken == leaseToken, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    public async Task FinishAsync(Guid conversationId, Guid leaseToken, long sequence, CancellationToken cancellationToken)
    {
        if (await db.AssistantTurns.Where(t => t.ConversationId == conversationId && t.LeaseToken == leaseToken && t.Sequence <= sequence)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            await ReleaseAsync(conversationId, leaseToken, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task ReleaseAsync(Guid conversationId, Guid leaseToken, CancellationToken cancellationToken) =>
        db.AssistantTurns.Where(t => t.ConversationId == conversationId && t.LeaseToken == leaseToken)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseToken, (Guid?)null).SetProperty(t => t.LeaseUntilTicks, 0L), cancellationToken);
}
