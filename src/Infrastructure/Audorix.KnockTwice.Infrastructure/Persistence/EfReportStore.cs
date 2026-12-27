using Audorix.KnockTwice.Application.Moderation;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Moderation;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Reports of messages and people (Phase 131).</summary>
internal sealed class EfReportStore(ChatXDbContext db) : IReportStore
{
    public void Add(AbuseReport report) => db.AbuseReports.Add(report);

    public Task<AbuseReport?> FindAsync(Guid reportId, ReportScope scope, Guid viewerId, CancellationToken cancellationToken) =>
        Visible(scope, viewerId).FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

    public Task<AbuseReport?> FindOpenAsync(Guid reporterId, Guid reportedUserId, Guid? conversationId, Guid? messageId, CancellationToken cancellationToken) =>
        db.AbuseReports.AsNoTracking().FirstOrDefaultAsync(r => r.ReporterId == reporterId && r.ReportedUserId == reportedUserId && r.ClosedTicks == null
            && r.ConversationId == conversationId && r.MessageId == messageId, cancellationToken);

    public async Task<IReadOnlyList<AbuseReport>> ListAsync(ReportScope scope, Guid viewerId, bool open, int skip, int take, CancellationToken cancellationToken)
    {
        var found = Visible(scope, viewerId).AsNoTracking();
        found = open
            ? found.Where(r => r.ClosedTicks == null).OrderBy(r => r.CreatedTicks).ThenBy(r => r.Id)
            : found.Where(r => r.ClosedTicks != null).OrderByDescending(r => r.ClosedTicks).ThenBy(r => r.Id);
        return await found.Skip(skip).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<int> CountAsync(ReportScope scope, Guid viewerId, bool open, CancellationToken cancellationToken) =>
        Visible(scope, viewerId).CountAsync(r => r.ClosedTicks == null == open, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListAdministratorIdsAsync(CancellationToken cancellationToken) =>
        await (from ur in db.UserRoles
               join r in db.Roles on ur.RoleId equals r.Id
               join u in db.Users on ur.UserId equals u.Id
               where r.Name == Roles.InstallationAdministrator && u.DisabledAtUtc == null
               select u.Id).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<int> EraseClosedAsync(long closedUntilTicks, CancellationToken cancellationToken) =>
        db.AbuseReports.Where(r => r.ClosedTicks != null && r.ClosedTicks <= closedUntilTicks).ExecuteDeleteAsync(cancellationToken);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    private IQueryable<AbuseReport> Visible(ReportScope scope, Guid viewerId)
    {
        var others = db.AbuseReports.Where(r => r.ReportedUserId != viewerId);
        return scope.OrganizationId is { } organizationId ? others.Where(r => r.OrganizationId == organizationId) : others.Where(r => r.ForInstallation);
    }
}

internal sealed class AbuseReportConfiguration : IEntityTypeConfiguration<AbuseReport>
{
    public void Configure(EntityTypeBuilder<AbuseReport> builder)
    {
        builder.ToTable("abuse_reports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Reason).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.Comment).HasMaxLength(AbuseReport.CommentMaxLength);
        builder.Property(r => r.CloseNote).HasMaxLength(AbuseReport.NoteMaxLength);
        builder.Property(r => r.ClosedTicks).IsConcurrencyToken(); // Two reviewers cannot close it twice.
        builder.Ignore(r => r.MessageFiles);
        builder.Ignore(r => r.IsOpen);
        builder.HasIndex(r => new { r.OrganizationId, r.ClosedTicks, r.CreatedTicks });
        builder.HasIndex(r => new { r.ForInstallation, r.ClosedTicks, r.CreatedTicks });
        builder.HasIndex(r => new { r.ReporterId, r.ReportedUserId });
        builder.HasOne<Organization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.SetNull); // Reports the installation reviews too outlive the organization.
    }
}
