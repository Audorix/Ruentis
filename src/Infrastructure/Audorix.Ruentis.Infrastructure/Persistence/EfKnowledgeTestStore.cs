using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>Test questions for approved knowledge, and how they went (Phase 99).</summary>
internal sealed class EfKnowledgeTestStore(RuentisDbContext db) : IKnowledgeTestStore
{
    public async Task<IReadOnlyList<KnowledgeTestQuestion>> ListQuestionsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.KnowledgeTestQuestions.AsNoTracking().Where(q => q.OrganizationId == organizationId).OrderBy(q => q.AddedAtTicks).ThenBy(q => q.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<KnowledgeTestQuestion?> FindQuestionAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        db.KnowledgeTestQuestions.FirstOrDefaultAsync(q => q.Id == id && q.OrganizationId == organizationId, cancellationToken);

    public void Add(KnowledgeTestQuestion question) => db.KnowledgeTestQuestions.Add(question);

    public void Remove(KnowledgeTestQuestion question) => db.KnowledgeTestQuestions.Remove(question);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public async Task<IReadOnlyList<KnowledgeTestRunView>> ListRunsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        // Running until the worker has noted how it ended, which is a moment after the job is done.
        var runs = await db.KnowledgeTestRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId).OrderByDescending(r => r.StartedAtTicks)
            .Select(r => new
            {
                Run = r,
                Running = r.FinishedAtTicks == 0 && db.AiJobs.Any(j => j.Id == r.Id && j.State != AiJobState.Cancelled),
                Total = db.KnowledgeTestResults.Count(x => x.RunId == r.Id),
                Waiting = db.KnowledgeTestResults.Count(x => x.RunId == r.Id && x.Verdict == KnowledgeVerdict.Waiting),
                Right = db.KnowledgeTestResults.Count(x => x.RunId == r.Id && x.Verdict == KnowledgeVerdict.Right),
                Failed = db.KnowledgeTestResults.Count(x => x.RunId == r.Id && x.Verdict == KnowledgeVerdict.Failed),
            }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return runs.Select(r => new KnowledgeTestRunView(r.Run, r.Running, r.Total, r.Total - r.Waiting, r.Right, r.Failed)).ToList();
    }

    public async Task<IReadOnlyList<KnowledgeTestResult>> ListResultsAsync(Guid runId, CancellationToken cancellationToken) =>
        await db.KnowledgeTestResults.AsNoTracking().Where(r => r.RunId == runId).OrderBy(r => r.Position).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task StartAsync(KnowledgeTestRun run, IReadOnlyList<KnowledgeTestResult> results, AiJob job, CancellationToken cancellationToken)
    {
        db.KnowledgeTestRuns.Add(run);
        db.KnowledgeTestResults.AddRange(results);
        db.AiJobs.Add(job);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        var old = await db.KnowledgeTestRuns.Where(r => r.OrganizationId == run.OrganizationId).OrderByDescending(r => r.StartedAtTicks).Skip(KnowledgeTestRun.Kept)
            .Select(r => r.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        await db.KnowledgeTestRuns.Where(r => old.Contains(r.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<string?> FindLanguageAsync(Guid runId, CancellationToken cancellationToken) =>
        db.KnowledgeTestRuns.Where(r => r.Id == runId).Select(r => (string?)r.Language).FirstOrDefaultAsync(cancellationToken);

    public Task<KnowledgeTestResult?> FindNextAsync(Guid runId, CancellationToken cancellationToken) =>
        db.KnowledgeTestResults.AsNoTracking().Where(r => r.RunId == runId && r.Verdict == KnowledgeVerdict.Waiting).OrderBy(r => r.Position).FirstOrDefaultAsync(cancellationToken);

    public Task SaveAsync(KnowledgeTestResult result, CancellationToken cancellationToken) =>
        db.KnowledgeTestResults.Where(r => r.RunId == result.RunId && r.Position == result.Position).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Verdict, result.Verdict)
            .SetProperty(r => r.Answer, result.Answer)
            .SetProperty(r => r.Reason, result.Reason)
            .SetProperty(r => r.SourceIds, result.SourceIds), cancellationToken);

    public Task FinishAsync(Guid runId, string? errorCode, long nowTicks, CancellationToken cancellationToken) =>
        db.KnowledgeTestRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ErrorCode, errorCode)
            .SetProperty(r => r.FinishedAtTicks, nowTicks), cancellationToken);
}

internal sealed class KnowledgeTestQuestionConfiguration : IEntityTypeConfiguration<KnowledgeTestQuestion>
{
    public void Configure(EntityTypeBuilder<KnowledgeTestQuestion> builder)
    {
        builder.ToTable("knowledge_test_questions");
        builder.Property(q => q.Id).ValueGeneratedNever();
        builder.Property(q => q.Question).HasMaxLength(KnowledgeTestQuestion.QuestionMaxLength);
        builder.Property(q => q.Expected).HasMaxLength(KnowledgeTestQuestion.ExpectedMaxLength);
        builder.HasOne<Organization>().WithMany().HasForeignKey(q => q.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class KnowledgeTestRunConfiguration : IEntityTypeConfiguration<KnowledgeTestRun>
{
    public void Configure(EntityTypeBuilder<KnowledgeTestRun> builder)
    {
        builder.ToTable("knowledge_test_runs");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Language).HasMaxLength(8);
        builder.Property(r => r.Model).HasMaxLength(AiSetting.ModelMaxLength);
        builder.Property(r => r.ErrorCode).HasMaxLength(64);
        builder.HasOne<Organization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class KnowledgeTestResultConfiguration : IEntityTypeConfiguration<KnowledgeTestResult>
{
    public void Configure(EntityTypeBuilder<KnowledgeTestResult> builder)
    {
        builder.ToTable("knowledge_test_results");
        builder.HasKey(r => new { r.RunId, r.Position });
        builder.Property(r => r.Question).HasMaxLength(KnowledgeTestQuestion.QuestionMaxLength);
        builder.Property(r => r.Expected).HasMaxLength(KnowledgeTestQuestion.ExpectedMaxLength);
        builder.Property(r => r.Verdict).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.SourceIds).HasMaxLength(200);
        builder.HasOne<KnowledgeTestRun>().WithMany().HasForeignKey(r => r.RunId).OnDelete(DeleteBehavior.Cascade);
    }
}
