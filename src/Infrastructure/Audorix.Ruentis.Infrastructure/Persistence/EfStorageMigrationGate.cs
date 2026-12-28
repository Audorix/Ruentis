using Audorix.Ruentis.Application.Attachments;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

internal sealed class EfStorageMigrationGate(RuentisDbContext db) : IStorageMigrationGate
{
    private static readonly string[] ClosedStates = ["CuttingOver", "AwaitingRestart", "RollbackCuttingOver", "RollbackAwaitingRestart"];

    public Task<bool> IsClosedAsync(CancellationToken cancellationToken) =>
        db.AttachmentStorageMigrationJobs.AsNoTracking().AnyAsync(job => ClosedStates.Contains(job.State), cancellationToken);
}
