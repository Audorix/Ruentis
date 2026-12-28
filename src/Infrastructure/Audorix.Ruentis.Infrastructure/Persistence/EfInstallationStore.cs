using Audorix.Ruentis.Application.Installations;
using Audorix.Ruentis.Domain.Installations;
using Audorix.Ruentis.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Ruentis.Infrastructure.Persistence;

internal sealed class EfInstallationStore(RuentisDbContext db) : IInstallationStore
{
    public Task<Installation?> FindAsync(CancellationToken cancellationToken) =>
        db.Installations.SingleOrDefaultAsync(cancellationToken);

    public async Task<bool> TryAddAsync(Installation installation, CancellationToken cancellationToken)
    {
        if (await db.Installations.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var entry = db.Installations.Add(installation);
        entry.Property<int>(InstallationConfiguration.SingletonColumn).CurrentValue = 1;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            // Lost a race against another initializer: the unique singleton index rejected the row.
            entry.State = EntityState.Detached;
            if (await db.Installations.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            throw;
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
