using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Attachments;
using Audorix.Ruentis.Domain.Organizations;
using Audorix.Ruentis.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.Ruentis.Infrastructure.Persistence;

/// <summary>The queue for AI providers (Phase 91), in the database like the other background work, so it needs nothing else and survives a restart.</summary>
internal sealed class EfAiJobStore(RuentisDbContext db) : IAiJobStore
{
    public async Task AddAsync(AiJob job, byte[] audio, CancellationToken cancellationToken)
    {
        db.AiJobs.Add(job);
        db.AiJobAudio.Add(AiJobAudio.Of(job.Id, audio));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }

    public Task<AiJob?> FindLatestAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken) =>
        Of(organizationId, userId, kind).AsNoTracking().OrderByDescending(j => j.RequestedTicks).FirstOrDefaultAsync(cancellationToken);

    public Task<byte[]?> ReadAudioAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.AiJobAudio.AsNoTracking().Where(a => a.JobId == jobId).Select(a => a.Content).FirstOrDefaultAsync(cancellationToken);

    public async Task<AiJob?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = db.AiJobs.Where(j => (j.State == AiJobState.Waiting || j.State == AiJobState.Running) && j.AvailableTicks <= nowTicks);
        var id = await due.Where(j => !db.AiJobs.Any(o => o.OrganizationId == j.OrganizationId && o.State == AiJobState.Running && o.AvailableTicks > nowTicks))
            .OrderBy(j => j.AvailableTicks).Select(j => (Guid?)j.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (id is null || await due.Where(j => j.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, AiJobState.Running)
                .SetProperty(j => j.LeaseToken, leaseToken)
                .SetProperty(j => j.AvailableTicks, leaseUntilTicks)
                .SetProperty(j => j.Attempts, j => j.Attempts + 1), cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        return await db.AiJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RenewAsync(Guid jobId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken) =>
        await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s.SetProperty(j => j.AvailableTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1;

    public async Task<bool> FinishAsync(Guid jobId, Guid leaseToken, AiJobState state, string? result, string? errorCode, long nowTicks, CancellationToken cancellationToken)
    {
        if (await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, state)
                .SetProperty(j => j.LeaseToken, (Guid?)null)
                .SetProperty(j => j.Result, result)
                .SetProperty(j => j.ErrorCode, errorCode)
                .SetProperty(j => j.FinishedTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 0)
        {
            return false;
        }

        await EraseAudioAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task RetryLaterAsync(Guid jobId, Guid leaseToken, string errorCode, long atTicks, CancellationToken cancellationToken) =>
        Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Waiting)
            .SetProperty(j => j.LeaseToken, (Guid?)null)
            .SetProperty(j => j.ErrorCode, errorCode)
            .SetProperty(j => j.AvailableTicks, atTicks), cancellationToken);

    public async Task<bool> CancelAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken) =>
        await StopAsync(db.AiJobs.Where(j => j.Id == jobId), null, nowTicks, cancellationToken).ConfigureAwait(false) == 1;

    public Task<int> CancelAllAsync(Guid organizationId, AiCapability capability, AiJobKind? kind, string errorCode, long nowTicks, CancellationToken cancellationToken) =>
        StopAsync(db.AiJobs.Where(j => j.OrganizationId == organizationId && j.Capability == capability && (kind == null || j.Kind == kind)), errorCode, nowTicks, cancellationToken);

    public async Task<bool> RestartAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken) =>
        await db.AiJobs.Where(j => j.Id == jobId && j.State == AiJobState.Failed).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Waiting)
            .SetProperty(j => j.Attempts, 0)
            .SetProperty(j => j.ErrorCode, (string?)null)
            .SetProperty(j => j.FinishedTicks, 0L)
            .SetProperty(j => j.AvailableTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task RemoveAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken) =>
        Of(organizationId, userId, kind).ExecuteDeleteAsync(cancellationToken);

    public Task<int> PurgeAsync(long finishedUntilTicks, CancellationToken cancellationToken) =>
        db.AiJobs.Where(j => j.FinishedTicks > 0 && j.FinishedTicks <= finishedUntilTicks).ExecuteDeleteAsync(cancellationToken);

    public async Task<bool> AddForAttachmentAsync(AiJob job, CancellationToken cancellationToken)
    {
        await db.AiJobs.Where(j => j.AttachmentId == job.AttachmentId && j.FinishedTicks > 0).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.AiJobs.Add(job);
        var added = await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.Entry(job).State = EntityState.Detached;
        return added;
    }

    public Task<AiJob?> FindForAttachmentAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.AiJobs.AsNoTracking().FirstOrDefaultAsync(j => j.AttachmentId == attachmentId, cancellationToken);

    public Task<AttachmentTranscript?> FindTranscriptAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.AttachmentTranscripts.AsNoTracking().FirstOrDefaultAsync(t => t.AttachmentId == attachmentId, cancellationToken);

    public async Task<Guid?> ChangeTranscriptAsync(
        Guid attachmentId, int revision, Action<AttachmentTranscript> change, DateTimeOffset nowUtc, TimeSpan publishRetry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        db.ChangeTracker.Clear();
        var transcript = await db.AttachmentTranscripts.FirstOrDefaultAsync(t => t.AttachmentId == attachmentId, cancellationToken).ConfigureAwait(false);
        if (transcript is null || transcript.Revision != revision)
        {
            throw new ConflictException("transcript_changed");
        }

        change(transcript);
        if (transcript.Revision == revision)
        {
            return null;
        }

        var message = await db.ConversationEvents.AsNoTracking().FirstAsync(e => e.Id == transcript.MessageId, cancellationToken).ConfigureAwait(false);
        var update = OutboxMessage.Create(Guid.CreateVersion7(nowUtc), message, OutboxMessage.MessageUpdated, nowUtc, publishRetry);
        db.OutboxMessages.Add(update);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("transcript_changed");
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        return update.Id;
    }

    public async Task<Guid?> FinishTranscriptAsync(AiJob job, Guid leaseToken, StoredTranscript transcript, DateTimeOffset nowUtc, TimeSpan publishRetry, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await Held(job.Id, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, AiJobState.Done)
                .SetProperty(j => j.LeaseToken, (Guid?)null)
                .SetProperty(j => j.ErrorCode, (string?)null)
                .SetProperty(j => j.Result, (string?)null)
                .SetProperty(j => j.FinishedTicks, nowUtc.UtcTicks), cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        var ready = db.Attachments.Where(a => a.Id == job.AttachmentId && a.Status == AttachmentStatus.Ready && a.MessageEntryId != null);
        if (await db.ConversationEvents.AsNoTracking().FirstOrDefaultAsync(e => ready.Any(a => a.MessageEntryId == e.Id), cancellationToken).ConfigureAwait(false) is not { } message)
        {
            return null; // The deletion removes the job as well.
        }

        var saved = AttachmentTranscript.Of(job.AttachmentId!.Value, message.ConversationId, message.Id, transcript.Text, transcript.Lines, nowUtc);
        var update = OutboxMessage.Create(Guid.CreateVersion7(nowUtc), message, OutboxMessage.MessageUpdated, nowUtc, publishRetry);
        await db.AttachmentTranscripts.Where(t => t.AttachmentId == job.AttachmentId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.AttachmentTranscripts.Add(saved);
        db.OutboxMessages.Add(update);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();

        // A deletion at this moment may not have seen the text yet.
        if (!await ready.AnyAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await db.AttachmentTranscripts.Where(t => t.AttachmentId == job.AttachmentId).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return update.Id;
    }

    public Task<RecordingNotes?> FindNotesAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.RecordingNotes.AsNoTracking().FirstOrDefaultAsync(n => n.AttachmentId == attachmentId, cancellationToken);

    public async Task<bool> FinishNotesAsync(AiJob job, Guid leaseToken, string content, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await Held(job.Id, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, AiJobState.Done)
                .SetProperty(j => j.LeaseToken, (Guid?)null)
                .SetProperty(j => j.ErrorCode, (string?)null)
                .SetProperty(j => j.FinishedTicks, nowUtc.UtcTicks), cancellationToken).ConfigureAwait(false) == 0
            || await FindTranscriptAsync(job.AttachmentId!.Value, cancellationToken).ConfigureAwait(false) is not { } transcript)
        {
            return false; // The deletion of the message removes the job as well.
        }

        db.ChangeTracker.Clear();
        var notes = await db.RecordingNotes.FirstOrDefaultAsync(n => n.AttachmentId == job.AttachmentId, cancellationToken).ConfigureAwait(false);
        if (notes is null)
        {
            notes = RecordingNotes.For(transcript);
            db.RecordingNotes.Add(notes);
        }

        // A transcript deleted in this moment refuses the notes: they belong to it in the database.
        notes.Write(content, nowUtc);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        return true;
    }

    public async Task<Guid?> ChangeNotesAsync(
        Guid attachmentId, int revision, Action<RecordingNotes> change, DateTimeOffset nowUtc, TimeSpan publishRetry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        db.ChangeTracker.Clear();
        var notes = await db.RecordingNotes.FirstOrDefaultAsync(n => n.AttachmentId == attachmentId, cancellationToken).ConfigureAwait(false);
        if (notes?.Content is null || notes.Revision != revision)
        {
            throw new ConflictException("notes_changed");
        }

        change(notes);
        if (notes.Revision == revision)
        {
            return null;
        }

        OutboxMessage? update = null;
        if (notes.WasShared)
        {
            var message = await db.ConversationEvents.AsNoTracking().FirstAsync(e => e.Id == notes.MessageId, cancellationToken).ConfigureAwait(false);
            update = OutboxMessage.Create(Guid.CreateVersion7(nowUtc), message, OutboxMessage.MessageUpdated, nowUtc, publishRetry);
            db.OutboxMessages.Add(update);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("notes_changed");
        }
        finally
        {
            db.ChangeTracker.Clear();
        }

        return update?.Id;
    }

    public async Task<bool> SaveProgressAsync(Guid jobId, Guid leaseToken, string result, int percent, int audioSeconds, CancellationToken cancellationToken) =>
        await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.Result, result)
            .SetProperty(j => j.Progress, percent)
            .SetProperty(j => j.AudioSeconds, audioSeconds)
            .SetProperty(j => j.ErrorCode, (string?)null)
            .SetProperty(j => j.Attempts, 1), cancellationToken).ConfigureAwait(false) == 1;

    public Task<bool> HasOthersWaitingAsync(Guid jobId, bool shortOnly, long nowTicks, CancellationToken cancellationToken) =>
        db.AiJobs.AnyAsync(j => j.Id != jobId && j.State == AiJobState.Waiting && j.AvailableTicks <= nowTicks && (!shortOnly || j.Kind != AiJobKind.Recording), cancellationToken);

    public async Task<bool> StandBackAsync(Guid jobId, Guid leaseToken, long nowTicks, CancellationToken cancellationToken) =>
        await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Waiting)
            .SetProperty(j => j.LeaseToken, (Guid?)null)
            .SetProperty(j => j.Attempts, 0)
            .SetProperty(j => j.AvailableTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    /// <summary>Without its lease a running job is given up by its worker within seconds, and what still arrives is not saved.</summary>
    private async Task<int> StopAsync(IQueryable<AiJob> jobs, string? errorCode, long nowTicks, CancellationToken cancellationToken)
    {
        var stopped = await jobs.Where(j => j.State == AiJobState.Waiting || j.State == AiJobState.Running).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Cancelled)
            .SetProperty(j => j.LeaseToken, (Guid?)null)
            .SetProperty(j => j.ErrorCode, errorCode)
            .SetProperty(j => j.FinishedTicks, nowTicks), cancellationToken).ConfigureAwait(false);
        await EraseAudioAsync(cancellationToken).ConfigureAwait(false);
        return stopped;
    }

    /// <summary>Of every job that no longer needs it, so that nothing stays after a crash in between.</summary>
    private Task<int> EraseAudioAsync(CancellationToken cancellationToken) =>
        db.AiJobAudio.Where(a => db.AiJobs.Any(j => j.Id == a.JobId && (j.State == AiJobState.Done || j.State == AiJobState.Cancelled))).ExecuteDeleteAsync(cancellationToken);

    private IQueryable<AiJob> Of(Guid organizationId, Guid userId, AiJobKind kind) =>
        db.AiJobs.Where(j => j.OrganizationId == organizationId && j.UserId == userId && j.Kind == kind);

    private IQueryable<AiJob> Held(Guid jobId, Guid leaseToken) =>
        db.AiJobs.Where(j => j.Id == jobId && j.LeaseToken == leaseToken && j.State == AiJobState.Running);
}

internal sealed class AiJobConfiguration : IEntityTypeConfiguration<AiJob>
{
    public void Configure(EntityTypeBuilder<AiJob> builder)
    {
        builder.ToTable("ai_jobs");
        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.Property(j => j.Capability).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(j => j.ContentType).HasMaxLength(100);
        builder.Property(j => j.ErrorCode).HasMaxLength(64);
        builder.Ignore(j => j.IsUnfinished);
        builder.HasIndex(j => new { j.State, j.AvailableTicks });
        builder.HasIndex(j => new { j.OrganizationId, j.UserId, j.RequestedTicks });
        builder.HasIndex(j => j.FinishedTicks);
        builder.HasIndex(j => j.AttachmentId).IsUnique(); // One at a time for a voice note.
        builder.HasOne<Attachment>().WithMany().HasForeignKey(j => j.AttachmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Organization>().WithMany().HasForeignKey(j => j.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<RuentisUser>().WithMany().HasForeignKey(j => j.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AttachmentTranscriptConfiguration : IEntityTypeConfiguration<AttachmentTranscript>
{
    public void Configure(EntityTypeBuilder<AttachmentTranscript> builder)
    {
        builder.ToTable("attachment_transcripts");
        builder.HasKey(t => t.AttachmentId);
        builder.Property(t => t.AttachmentId).ValueGeneratedNever();
        builder.HasIndex(t => t.MessageId);
        builder.Property(t => t.Revision).IsConcurrencyToken().HasDefaultValue(1);
        builder.HasOne<Attachment>().WithOne().HasForeignKey<AttachmentTranscript>(t => t.AttachmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RecordingNotesConfiguration : IEntityTypeConfiguration<RecordingNotes>
{
    public void Configure(EntityTypeBuilder<RecordingNotes> builder)
    {
        builder.ToTable("recording_notes");
        builder.HasKey(n => n.AttachmentId);
        builder.Property(n => n.AttachmentId).ValueGeneratedNever();
        builder.Property(n => n.Revision).IsConcurrencyToken();
        builder.HasOne<AttachmentTranscript>().WithOne().HasForeignKey<RecordingNotes>(n => n.AttachmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AiJobAudioConfiguration : IEntityTypeConfiguration<AiJobAudio>
{
    public void Configure(EntityTypeBuilder<AiJobAudio> builder)
    {
        builder.ToTable("ai_job_audio");
        builder.HasKey(a => a.JobId);
        builder.Property(a => a.JobId).ValueGeneratedNever();
        builder.HasOne<AiJob>().WithOne().HasForeignKey<AiJobAudio>(a => a.JobId).OnDelete(DeleteBehavior.Cascade);
    }
}
