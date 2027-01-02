using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Approved knowledge of organizations (Phase 98).</summary>
internal sealed class EfKnowledgeStore(RuentisDbContext db) : IKnowledgeStore
{
    public async Task<IReadOnlyList<KnowledgeItem>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
        (await db.KnowledgeSources.AsNoTracking().Where(s => s.OrganizationId == organizationId)
            .Select(s => new KnowledgeItem(s.Id, s.Kind, s.Title, s.Address, s.FileName, s.Text != string.Empty, s.ApprovedByUserId, s.ApprovedAtTicks, s.ChangedAtTicks, s.CheckedAtTicks, s.ErrorCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false)).OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id).ToList();

    public IAsyncEnumerable<KnowledgeSource> ReadApprovedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.KnowledgeSources.AsNoTracking().Where(s => s.OrganizationId == organizationId && s.Text != string.Empty).OrderBy(s => s.Id).AsAsyncEnumerable();

    public async Task<long> MeasureApprovedAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.KnowledgeSources.Where(s => s.OrganizationId == organizationId).SumAsync(s => (long)s.Text.Length, cancellationToken).ConfigureAwait(false);

    public async Task EraseAnswersAsync(Guid organizationId, Guid sourceId, CancellationToken cancellationToken)
    {
        var id = sourceId.ToString();
        await db.ProposedAnswers.Where(a => a.SourceIds.Contains(id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.KnowledgeTestResults.Where(r => r.SourceIds.Contains(id) && db.KnowledgeTestRuns.Any(run => run.Id == r.RunId && run.OrganizationId == organizationId))
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Answer, (string?)null)
                .SetProperty(r => r.Reason, (string?)null)
                .SetProperty(r => r.Erased, true), cancellationToken).ConfigureAwait(false);
    }

    public Task<int> CountAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.KnowledgeSources.CountAsync(s => s.OrganizationId == organizationId, cancellationToken);

    public Task<bool> HasAddressAsync(Guid organizationId, string address, CancellationToken cancellationToken) =>
        db.KnowledgeSources.AnyAsync(s => s.OrganizationId == organizationId && s.Address == address, cancellationToken);

    public Task<KnowledgeSource?> FindAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        db.KnowledgeSources.FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == organizationId, cancellationToken);

    public async Task<KnowledgeSource?> ClaimDuePageAsync(long nowTicks, long againTicks, CancellationToken cancellationToken)
    {
        while (await db.KnowledgeSources.AsNoTracking().Where(s => s.NextCheckTicks <= nowTicks).OrderBy(s => s.NextCheckTicks).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } due)
        {
            if (await db.KnowledgeSources.Where(s => s.Id == due.Id && s.NextCheckTicks == due.NextCheckTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextCheckTicks, againTicks), cancellationToken).ConfigureAwait(false) == 1)
            {
                return due;
            }
        }

        return null;
    }

    public Task SavePageAsync(Guid id, string text, long changedAtTicks, long checkedAtTicks, long nextCheckTicks, CancellationToken cancellationToken) =>
        db.KnowledgeSources.Where(s => s.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Text, text)
            .SetProperty(x => x.ChangedAtTicks, changedAtTicks)
            .SetProperty(x => x.CheckedAtTicks, checkedAtTicks)
            .SetProperty(x => x.NextCheckTicks, nextCheckTicks)
            .SetProperty(x => x.ErrorCode, (string?)null), cancellationToken);

    public Task SavePageErrorAsync(Guid id, string errorCode, bool eraseText, long nowTicks, long nextCheckTicks, CancellationToken cancellationToken) =>
        db.KnowledgeSources.Where(s => s.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.ErrorCode, errorCode)
            .SetProperty(x => x.NextCheckTicks, nextCheckTicks)
            .SetProperty(x => x.ChangedAtTicks, x => eraseText && x.Text != string.Empty ? nowTicks : x.ChangedAtTicks)
            .SetProperty(x => x.Text, x => eraseText ? string.Empty : x.Text), cancellationToken);

    public void Add(KnowledgeSource source) => db.KnowledgeSources.Add(source);

    public void Remove(KnowledgeSource source) => db.KnowledgeSources.Remove(source);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);
}

internal sealed class KnowledgeSourceConfiguration : IEntityTypeConfiguration<KnowledgeSource>
{
    public void Configure(EntityTypeBuilder<KnowledgeSource> builder)
    {
        builder.ToTable("knowledge_sources");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.Title).HasMaxLength(KnowledgeSource.TitleMaxLength);
        builder.Property(s => s.Address).HasMaxLength(KnowledgeSource.AddressMaxLength);
        builder.Property(s => s.FileName).HasMaxLength(KnowledgeSource.FileNameMaxLength);
        builder.Property(s => s.ErrorCode).HasMaxLength(64);
        builder.HasIndex(s => new { s.OrganizationId, s.Address }).IsUnique();
        builder.HasIndex(s => s.NextCheckTicks);
        builder.HasOne<Organization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
