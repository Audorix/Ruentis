using Audorix.Ruentis.Application.Recurring;
using Audorix.Ruentis.Domain.Recurring;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Recurring tasks (Phase 174). Times are UTC ticks so every database can compare them.</summary>
internal sealed class EfRecurringTaskStore(RuentisDbContext db) : IRecurringTaskStore
{
    public void Add(RecurringTask task) => db.RecurringTasks.Add(task);

    public void Remove(RecurringTask task) => db.RecurringTasks.Remove(task);

    public Task<RecurringTask?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.RecurringTasks.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RecurringTask>> ListMessagesAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.RecurringTasks.AsNoTracking().Where(t => t.UserId == userId && t.Kind == RecurringTask.Message).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<RecurringTask>> ListForModuleAsync(string kindPrefix, Guid? organizationId, CancellationToken cancellationToken) =>
        await db.RecurringTasks.AsNoTracking().Where(t => t.OrganizationId == organizationId && t.Kind.StartsWith(kindPrefix))
            .OrderBy(t => t.CreatedTicks).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<RecurringRun>> ListRunsAsync(Guid taskId, CancellationToken cancellationToken) =>
        await db.RecurringRuns.AsNoTracking().Where(r => r.TaskId == taskId).OrderByDescending(r => r.DueTicks).Take(RecurringRun.KeptPerTask)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<RecurringTask?> ClaimAsync(IReadOnlyCollection<string> kinds, long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = db.RecurringTasks.Where(t => !t.IsPaused && t.NextRunTicks <= nowTicks && t.LeaseUntilTicks <= nowTicks && kinds.Contains(t.Kind)
            && !db.RecurringTasks.Any(o => o.GroupKey == t.GroupKey && o.LeaseUntilTicks > nowTicks));
        foreach (var id in await due.OrderBy(t => t.NextRunTicks).Select(t => t.Id).Take(5).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            // Another server may have been quicker: the same conditions again, in one statement.
            if (await due.Where(t => t.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseToken, leaseToken).SetProperty(t => t.LeaseUntilTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1)
            {
                return await db.RecurringTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.LeaseToken == leaseToken, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    public async Task FinishAsync(RecurringTask claimed, Guid leaseToken, RecurringRun run, long? nextTicks, int failures, string? pauseCode, CancellationToken cancellationToken)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var mine = db.RecurringTasks.Where(t => t.Id == claimed.Id && t.LeaseToken == leaseToken);
                // Only if the person has not changed or paused it since.
                await mine.Where(t => t.NextRunTicks == claimed.NextRunTicks && !t.IsPaused).ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.NextRunTicks, t => nextTicks ?? t.NextRunTicks)
                    .SetProperty(t => t.Failures, failures)
                    .SetProperty(t => t.IsPaused, pauseCode != null)
                    .SetProperty(t => t.PauseCode, pauseCode), cancellationToken).ConfigureAwait(false);
                if (await mine.ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseToken, (Guid?)null).SetProperty(t => t.LeaseUntilTicks, 0L), cancellationToken).ConfigureAwait(false) == 1)
                {
                    db.RecurringRuns.Add(run);
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    var old = await db.RecurringRuns.Where(r => r.TaskId == claimed.Id).OrderByDescending(r => r.DueTicks).ThenByDescending(r => r.Id)
                        .Skip(RecurringRun.KeptPerTask).Select(r => r.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
                    if (old.Count > 0)
                    {
                        await db.RecurringRuns.Where(r => old.Contains(r.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                    }
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    public Task ReleaseAsync(Guid id, Guid leaseToken, CancellationToken cancellationToken) =>
        db.RecurringTasks.Where(t => t.Id == id && t.LeaseToken == leaseToken)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LeaseToken, (Guid?)null).SetProperty(t => t.LeaseUntilTicks, 0L), cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
