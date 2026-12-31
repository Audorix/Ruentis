using Audorix.Ruentis.Application.Integrations;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Integrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Secret addresses for incoming messages (Phase 169).</summary>
internal sealed class EfIncomingAddressStore(RuentisDbContext db) : IIncomingAddressStore
{
    public async Task<IReadOnlyList<IncomingAddress>> ListAsync(Guid conversationId, CancellationToken cancellationToken) =>
        await db.IncomingAddresses.Where(a => a.ConversationId == conversationId && a.RemovedAtTicks == null)
            .OrderBy(a => a.CreatedAtTicks).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<IncomingAddress?> FindBySecretAsync(string secretHash, CancellationToken cancellationToken) =>
        db.IncomingAddresses.AsNoTracking().FirstOrDefaultAsync(a => a.SecretHash == secretHash, cancellationToken);

    public Task TouchAsync(Guid addressId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken) =>
        db.IncomingAddresses.Where(a => a.Id == addressId && (a.LastUsedAtTicks == null || a.LastUsedAtTicks < ifBeforeTicks))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastUsedAtTicks, nowTicks), cancellationToken);

    public void Add(IncomingAddress address) => db.IncomingAddresses.Add(address);

    public async Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}

internal sealed class IncomingAddressConfiguration : IEntityTypeConfiguration<IncomingAddress>
{
    public void Configure(EntityTypeBuilder<IncomingAddress> builder)
    {
        builder.ToTable("incoming_addresses");
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(IncomingAddress.NameMaxLength);
        builder.Property(a => a.SecretHash).HasMaxLength(64);
        builder.Property(a => a.SecretEnding).HasMaxLength(8);
        builder.HasIndex(a => a.SecretHash).IsUnique();
        builder.HasIndex(a => a.OrganizationId);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(a => a.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
