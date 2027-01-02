using Audorix.Ruentis.Application.Tickets;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Domain.Tickets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Ticketing system connections and the tickets of support cases (Phase 86).</summary>
internal sealed class EfTicketStore(RuentisDbContext db) : ITicketStore
{
    public Task<TicketConnection?> FindConnectionAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.TicketConnections.FirstOrDefaultAsync(c => c.OrganizationId == organizationId, cancellationToken);

    public void Add(TicketConnection connection) => db.TicketConnections.Add(connection);

    public void Remove(TicketConnection connection) => db.TicketConnections.Remove(connection);

    public Task<ExternalTicket?> FindTicketAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.ExternalTickets.AsNoTracking().FirstOrDefaultAsync(t => t.ConversationId == conversationId, cancellationToken);

    public void Add(ExternalTicket ticket) => db.ExternalTickets.Add(ticket);

    public async Task<bool> RemoveTicketAsync(Guid conversationId, Guid requestId, CancellationToken cancellationToken) =>
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 1;

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public async Task<bool> ConfirmAsync(Guid conversationId, Guid requestId, TicketState state, long nowTicks, CancellationToken cancellationToken) =>
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.State, ExternalTicketState.Linked).SetProperty(t => t.TicketId, state.Id).SetProperty(t => t.Status, state.Status)
                .SetProperty(t => t.Payload, (string?)null).SetProperty(t => t.ErrorCode, (string?)null).SetProperty(t => t.CheckedAtTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task FailAsync(Guid conversationId, Guid requestId, string errorCode, long nextAttemptTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId && t.State == ExternalTicketState.Creating)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ErrorCode, errorCode).SetProperty(t => t.NextAttemptTicks, nextAttemptTicks), cancellationToken);

    public async Task<bool> ClaimAsync(Guid conversationId, bool byHand, long nowTicks, long untilTicks, CancellationToken cancellationToken) =>
        // An error means that no attempt is running.
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.State == ExternalTicketState.Creating && (t.NextAttemptTicks <= nowTicks || (byHand && t.ErrorCode != null)))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.NextAttemptTicks, untilTicks).SetProperty(t => t.Attempts, t => t.Attempts + 1).SetProperty(t => t.ErrorCode, (string?)null), cancellationToken)
            .ConfigureAwait(false) == 1;

    public Task<Guid?> FindDueAsync(long nowTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.State == ExternalTicketState.Creating && t.NextAttemptTicks <= nowTicks).OrderBy(t => t.NextAttemptTicks)
            .Select(t => (Guid?)t.ConversationId).FirstOrDefaultAsync(cancellationToken);

    public async Task<TicketConnection?> ClaimConnectionAsync(long nowTicks, long nextTicks, CancellationToken cancellationToken)
    {
        var id = await db.TicketConnections.Where(c => c.NotBeforeTicks <= nowTicks && db.ExternalTickets.Any(t => t.OrganizationId == c.OrganizationId
                && t.State == ExternalTicketState.Linked && t.Account == c.Account && t.Status != ExternalTicket.Closed && t.Status != ExternalTicket.Missing))
            .OrderBy(c => c.NotBeforeTicks).Select(c => (Guid?)c.OrganizationId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is not null && await db.TicketConnections.Where(c => c.OrganizationId == id && c.NotBeforeTicks <= nowTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.NotBeforeTicks, nextTicks), cancellationToken).ConfigureAwait(false) == 1
            ? await db.TicketConnections.AsNoTracking().FirstOrDefaultAsync(c => c.OrganizationId == id, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async Task<IReadOnlyList<ExternalTicket>> ListOpenAsync(TicketConnection connection, long checkedBeforeTicks, int take, CancellationToken cancellationToken) =>
        await db.ExternalTickets.AsNoTracking().Where(t => t.OrganizationId == connection.OrganizationId && t.State == ExternalTicketState.Linked && t.Provider == connection.Provider
                && t.Account == connection.Account && t.Status != ExternalTicket.Closed && t.Status != ExternalTicket.Missing && t.CheckedAtTicks < checkedBeforeTicks)
            .OrderBy(t => t.CheckedAtTicks).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task SetStatusAsync(ExternalTicket ticket, string status, long nowTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.ConversationId == ticket.ConversationId && t.RequestId == ticket.RequestId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, status).SetProperty(t => t.CheckedAtTicks, nowTicks), cancellationToken);

    public Task SetConnectionErrorAsync(Guid organizationId, string? errorCode, CancellationToken cancellationToken) =>
        db.TicketConnections.Where(c => c.OrganizationId == organizationId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ErrorCode, errorCode), cancellationToken);

    // ---- Updates (Phase 103) ---

    public Task<TicketUpdate?> FindUpdateAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.TicketUpdates.AsNoTracking().FirstOrDefaultAsync(u => u.ConversationId == conversationId, cancellationToken);

    public void Add(TicketUpdate update) => db.TicketUpdates.Add(update);

    public async Task<bool> RemoveUpdateAsync(Guid conversationId, Guid requestId, CancellationToken cancellationToken) =>
        await db.TicketUpdates.Where(u => u.ConversationId == conversationId && u.RequestId == requestId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 1;

    public async Task ConfirmUpdateAsync(TicketUpdate update, string status, long nowTicks, CancellationToken cancellationToken)
    {
        await db.ExternalTickets.Where(t => t.ConversationId == update.ConversationId && db.TicketUpdates.Any(u => u.ConversationId == t.ConversationId && u.RequestId == update.RequestId))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, status).SetProperty(t => t.CheckedAtTicks, nowTicks).SetProperty(t => t.UpdateSentAtTicks, nowTicks), cancellationToken)
            .ConfigureAwait(false);
        await RemoveUpdateAsync(update.ConversationId, update.RequestId, cancellationToken).ConfigureAwait(false);
    }

    public Task FailUpdateAsync(TicketUpdate update, string errorCode, long nextAttemptTicks, CancellationToken cancellationToken) =>
        db.TicketUpdates.Where(u => u.ConversationId == update.ConversationId && u.RequestId == update.RequestId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.ErrorCode, errorCode).SetProperty(u => u.NextAttemptTicks, nextAttemptTicks), cancellationToken);

    public async Task<bool> ClaimUpdateAsync(Guid conversationId, bool byHand, long nowTicks, long untilTicks, CancellationToken cancellationToken) =>
        await db.TicketUpdates.Where(u => u.ConversationId == conversationId && (u.NextAttemptTicks <= nowTicks || (byHand && u.ErrorCode != null)))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.NextAttemptTicks, untilTicks).SetProperty(u => u.Attempts, u => u.Attempts + 1).SetProperty(u => u.ErrorCode, (string?)null), cancellationToken)
            .ConfigureAwait(false) == 1;

    public Task<Guid?> FindDueUpdateAsync(long nowTicks, CancellationToken cancellationToken) =>
        db.TicketUpdates.Where(u => u.NextAttemptTicks <= nowTicks).OrderBy(u => u.NextAttemptTicks).Select(u => (Guid?)u.ConversationId).FirstOrDefaultAsync(cancellationToken);

    public async Task<(IReadOnlyList<ExternalTicket> Tickets, IReadOnlyList<TicketUpdate> Updates)> ListUnconfirmedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await db.ExternalTickets.AsNoTracking().Where(t => t.OrganizationId == organizationId && t.State == ExternalTicketState.Creating).OrderBy(t => t.CreatedAtTicks)
                .ToListAsync(cancellationToken).ConfigureAwait(false),
            await db.TicketUpdates.AsNoTracking().Where(u => db.ExternalTickets.Any(t => t.ConversationId == u.ConversationId && t.OrganizationId == organizationId)).OrderBy(u => u.CreatedAtTicks)
                .ToListAsync(cancellationToken).ConfigureAwait(false));
}

internal sealed class TicketUpdateConfiguration : IEntityTypeConfiguration<TicketUpdate>
{
    public void Configure(EntityTypeBuilder<TicketUpdate> builder)
    {
        builder.ToTable("ticket_updates");
        builder.HasKey(u => u.ConversationId);
        builder.Property(u => u.ErrorCode).HasMaxLength(64);
        builder.HasIndex(u => u.NextAttemptTicks);
        // Unlinking the ticket discards it too.
        builder.HasOne<ExternalTicket>().WithOne().HasForeignKey<TicketUpdate>(u => u.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TicketConnectionConfiguration : IEntityTypeConfiguration<TicketConnection>
{
    public void Configure(EntityTypeBuilder<TicketConnection> builder)
    {
        builder.ToTable("ticket_connections");
        builder.HasKey(c => c.OrganizationId);
        builder.Property(c => c.Provider).HasMaxLength(16);
        builder.Property(c => c.Account).HasMaxLength(TicketConnection.AccountMaxLength);
        builder.Property(c => c.ClientId).HasMaxLength(TicketConnection.ClientIdMaxLength);
        builder.Property(c => c.ErrorCode).HasMaxLength(64);
        builder.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ExternalTicketConfiguration : IEntityTypeConfiguration<ExternalTicket>
{
    public void Configure(EntityTypeBuilder<ExternalTicket> builder)
    {
        builder.ToTable("external_tickets");
        builder.HasKey(t => t.ConversationId);
        builder.Property(t => t.Provider).HasMaxLength(16);
        builder.Property(t => t.Account).HasMaxLength(TicketConnection.AccountMaxLength);
        builder.Property(t => t.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(t => t.TicketId).HasMaxLength(32);
        builder.Property(t => t.Status).HasMaxLength(32);
        builder.Property(t => t.ErrorCode).HasMaxLength(64);
        builder.HasIndex(t => new { t.State, t.NextAttemptTicks });
        builder.HasIndex(t => new { t.OrganizationId, t.CheckedAtTicks });
        builder.HasOne<Conversation>().WithMany().HasForeignKey(t => t.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
