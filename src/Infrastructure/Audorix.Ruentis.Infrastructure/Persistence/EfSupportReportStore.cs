using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Conversations;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Topics of support cases, one report per person and organization (Phase 100).</summary>
internal sealed class EfSupportReportStore(RuentisDbContext db) : ISupportReportStore
{
    public async Task<(SupportReport Report, bool Running)?> FindAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        // Until the worker has noted how it ended, which is a moment after the job is done.
        var found = await db.SupportReports.AsNoTracking().Where(r => r.OrganizationId == organizationId && r.UserId == userId)
            .Select(r => new { Report = r, Running = r.FinishedAtTicks == 0 && db.AiJobs.Any(j => j.Id == r.Id && j.State != AiJobState.Cancelled) })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return found is null ? null : (found.Report, found.Running);
    }

    public Task<SupportReport?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.SupportReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SupportReportCase>> ListCasesAsync(Guid reportId, CancellationToken cancellationToken) =>
        await db.SupportReportCases.AsNoTracking().Where(c => c.ReportId == reportId).OrderBy(c => c.Position).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SupportReportTopic>> ListTopicsAsync(Guid reportId, CancellationToken cancellationToken) =>
        await db.SupportReportTopics.AsNoTracking().Where(t => t.ReportId == reportId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task StartAsync(SupportReport report, IReadOnlyList<SupportReportCase> cases, AiJob job, CancellationToken cancellationToken)
    {
        await db.SupportReports.Where(r => r.OrganizationId == report.OrganizationId && r.UserId == report.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.SupportReports.Add(report);
        db.SupportReportCases.AddRange(cases);
        db.AiJobs.Add(job);

        // Asked twice at the same moment: one of them is enough.
        if (!await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new Application.Common.ConflictException("support_report_running");
        }

        db.ChangeTracker.Clear();
    }

    public async Task SortAsync(Guid reportId, IReadOnlyDictionary<Guid, string?> topics, CancellationToken cancellationToken)
    {
        foreach (var group in topics.GroupBy(t => t.Value, t => t.Key))
        {
            var ids = group.ToList();
            await db.SupportReportCases.Where(c => c.ReportId == reportId && ids.Contains(c.ConversationId)).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Sorted, true)
                .SetProperty(c => c.Topic, group.Key), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DescribeAsync(Guid reportId, IReadOnlyDictionary<string, string> renamed, IReadOnlyList<SupportReportTopic> topics, CancellationToken cancellationToken)
    {
        foreach (var (from, to) in renamed)
        {
            await db.SupportReportCases.Where(c => c.ReportId == reportId && c.Topic == from).ExecuteUpdateAsync(s => s.SetProperty(c => c.Topic, to), cancellationToken).ConfigureAwait(false);
        }

        await db.SupportReportTopics.Where(t => t.ReportId == reportId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.SupportReportTopics.AddRange(topics);
        await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false); // Otherwise the report was just deleted.
        db.ChangeTracker.Clear();
    }

    public Task FinishAsync(Guid reportId, string? errorCode, long nowTicks, CancellationToken cancellationToken) =>
        db.SupportReports.Where(r => r.Id == reportId).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ErrorCode, errorCode)
            .SetProperty(r => r.FinishedAtTicks, nowTicks), cancellationToken);

    public Task RemoveAsync(Guid reportId, CancellationToken cancellationToken) =>
        db.SupportReports.Where(r => r.Id == reportId).ExecuteDeleteAsync(cancellationToken);

    public Task<int> PurgeAsync(long startedUntilTicks, CancellationToken cancellationToken) =>
        db.SupportReports.Where(r => r.StartedAtTicks <= startedUntilTicks).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class SupportReportConfiguration : IEntityTypeConfiguration<SupportReport>
{
    public void Configure(EntityTypeBuilder<SupportReport> builder)
    {
        builder.ToTable("support_reports");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Language).HasMaxLength(8);
        builder.Property(r => r.Model).HasMaxLength(AiSetting.ModelMaxLength);
        builder.Property(r => r.ErrorCode).HasMaxLength(64);
        builder.HasIndex(r => new { r.OrganizationId, r.UserId }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SupportReportCaseConfiguration : IEntityTypeConfiguration<SupportReportCase>
{
    public void Configure(EntityTypeBuilder<SupportReportCase> builder)
    {
        builder.ToTable("support_report_cases");
        builder.HasKey(c => new { c.ReportId, c.ConversationId });
        builder.Property(c => c.Topic).HasMaxLength(SupportReport.TopicMaxLength);
        builder.HasOne<SupportReport>().WithMany().HasForeignKey(c => c.ReportId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(c => c.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SupportReportTopicConfiguration : IEntityTypeConfiguration<SupportReportTopic>
{
    public void Configure(EntityTypeBuilder<SupportReportTopic> builder)
    {
        builder.ToTable("support_report_topics");
        builder.HasKey(t => new { t.ReportId, t.Topic });
        builder.Property(t => t.Topic).HasMaxLength(SupportReport.TopicMaxLength);
        builder.Property(t => t.About).HasMaxLength(SupportReport.AboutMaxLength);
        builder.HasOne<SupportReport>().WithMany().HasForeignKey(t => t.ReportId).OnDelete(DeleteBehavior.Cascade);
    }
}
