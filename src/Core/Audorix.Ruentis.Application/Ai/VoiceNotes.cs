using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Application.Translation;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Attachments;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Ai;

/// <param name="Job">What waits, runs or went wrong; null once there is a text, and when nobody has asked.</param>
/// <param name="Text">What is said; empty when nobody speaks.</param>
/// <param name="CanCancel">The caller asked for it, and it is not finished.</param>
/// <param name="Lines">For a long recording: the text with its times (Phase 93).</param>
/// <param name="Review">When there is a text (Phase 94).</param>
public sealed record TranscriptView(string? Text, AiJob? Job, bool CanCancel, IReadOnlyList<TranscriptLine>? Lines = null, TranscriptReview? Review = null);

/// <summary>What people did with a transcript (Phase 94).</summary>
/// <param name="CanCorrect">The caller may correct and approve it.</param>
/// <param name="Corrected">Who changed it last, and when; null while it is what the AI wrote. Without a person when the account is gone.</param>
/// <param name="Approved">Who approved it as it is now.</param>
public sealed record TranscriptReview(int Revision, bool CanCorrect, (UserSummary? By, DateTimeOffset At)? Corrected, (UserSummary? By, DateTimeOffset At)? Approved);

/// <summary>What the caller can have turned into text in a conversation: null, or an error code that says why not.</summary>
/// <param name="VoiceNotes">Audio of up to five minutes.</param>
/// <param name="Recordings">Longer audio, and videos (Phase 93).</param>
/// <param name="Provider">Who receives it, when one of them is possible.</param>
/// <param name="CanCorrect">The caller may correct and approve the texts of everybody's recordings (Phase 94), not only of their own.</param>
public sealed record TranscriptionChoice(string? VoiceNotes, string? Recordings, AiTextProvider? Provider, bool CanCorrect = false);

/// <summary>
/// Voice notes, and since Phase 93 long recordings, as text (ADR-056, ADR-084): on request, in organizations whose owners allow it. The
/// text belongs to the message, so everybody who can read that sees it, and it is paid for once.
/// </summary>
public sealed class VoiceNoteService(IAiJobStore store, AiService ai, AttachmentService attachments, ConversationService conversations, MessagingService messaging, IUserDirectory directory, TimeProvider time)
{
    public const int MaxSeconds = 5 * 60;

    /// <summary>What providers usually take in one request.</summary>
    public const long MaxBytes = 25L * 1024 * 1024;

    /// <summary>A text that nobody was told about is published after this time.</summary>
    internal static readonly TimeSpan PublishRetry = TimeSpan.FromSeconds(10);

    /// <summary>Whether the caller can have recordings of this conversation turned into text, and who receives them.</summary>
    public async Task<TranscriptionChoice> FindAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        if (me.IsVisitor || conversation.OrganizationId is not { } organizationId)
        {
            return new TranscriptionChoice(MessageTranslationService.NotAllowed, MessageTranslationService.NotAllowed, null);
        }

        var allowed = await ai.FindAllowedSpeechAsync(organizationId, cancellationToken).ConfigureAwait(false);
        if (allowed is { VoiceNotes: false, Recordings: false })
        {
            return new TranscriptionChoice("ai_off", "ai_off", null, CanCorrectAll(conversation, me));
        }

        var found = await ai.FindAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false);
        return new TranscriptionChoice(allowed.VoiceNotes ? found.Reason : "ai_off", allowed.Recordings ? found.Reason : "ai_off", found.Provider, CanCorrectAll(conversation, me));
    }

    public async Task<TranscriptView> GetAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await RequireRecordingAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    // ---- Corrections (Phase 94, ADR-085) ---

    /// <summary>
    /// Replaces the text, for everybody. A long recording keeps its times: <paramref name="lines"/> are the texts of its lines in
    /// their order, and a line without text goes. A correction ends an approval, unless it is approved at once.
    /// </summary>
    public async Task<TranscriptView> CorrectAsync(
        Guid userId, Guid attachmentId, int revision, string? text, IReadOnlyList<string?>? lines, bool approve, CancellationToken cancellationToken)
    {
        var file = await RequireCorrectableAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await PublishAsync(await store.ChangeTranscriptAsync(attachmentId, revision, transcript =>
        {
            var written = RecordingService.ReadLines(transcript.Lines);
            if (written is null)
            {
                transcript.Correct(text is null ? throw new RequestValidationException("text", "transcript_invalid") : Clean(text, MaxTextLength, keepBreaks: true), null, userId, now);
            }
            else
            {
                if (lines is null || lines.Count != written.Count)
                {
                    throw new RequestValidationException("lines", "transcript_invalid");
                }

                var corrected = written.Zip(lines, (line, said) => line with { Text = Clean(said, MaxLineLength, keepBreaks: false) }).Where(l => l.Text.Length > 0).ToList();
                if (corrected.Sum(l => (long)l.Text.Length) > MaxRecordingLength)
                {
                    throw new RequestValidationException("lines", "transcript_too_long");
                }

                var (all, json) = RecordingService.WriteLines(corrected);
                transcript.Correct(all, json, userId, now);
            }

            if (approve)
            {
                transcript.SetApproved(true, userId, now);
            }
        }, now, PublishRetry, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Says that the text is right, or takes that back. Search finds approved texts only.</summary>
    public async Task<TranscriptView> ApproveAsync(Guid userId, Guid attachmentId, int revision, bool approved, CancellationToken cancellationToken)
    {
        var file = await RequireCorrectableAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await PublishAsync(await store.ChangeTranscriptAsync(attachmentId, revision, t => t.SetApproved(approved, userId, now), now, PublishRetry, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);
        return await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    private const int MaxTextLength = 50_000;
    private const int MaxLineLength = 5_000;
    private const int MaxRecordingLength = 500_000;

    private static string Clean(string? text, int maxLength, bool keepBreaks)
    {
        var clean = new string((text ?? string.Empty).ReplaceLineEndings("\n").Select(c => c == '\n' && keepBreaks ? c : char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length <= maxLength ? clean : throw new RequestValidationException(keepBreaks ? "text" : "lines", "transcript_too_long");
    }

    /// <summary>As for deleting messages: managers of a group or channel. In support conversations everybody who answers there.</summary>
    private static bool CanCorrectAll(Conversation conversation, ConversationParticipant me) => !me.IsVisitor && !me.IsBot && conversation.ArchivedAtUtc is null && conversation.Type switch
    {
        ConversationType.Group or ConversationType.Channel => me.Can(ConversationPermission.ManageMembers),
        ConversationType.Website => true,
        _ => false,
    };

    private async Task<bool> CanCorrectAsync(Guid userId, Attachment file, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false);
        return conversation.ArchivedAtUtc is null && ((file.OwnerUserId == userId && !me.IsVisitor) || CanCorrectAll(conversation, me));
    }

    /// <summary>
    /// Phase 95: whoever may correct the transcript, in conversations of an organization. Not in support conversations, where
    /// shared notes would reach the visitor.
    /// </summary>
    internal async Task<bool> CanWriteNotesAsync(Guid userId, Attachment file, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false);
        return conversation.OrganizationId is not null && conversation.Type != ConversationType.Website && !me.IsBot
            && await CanCorrectAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Attachment> RequireCorrectableAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await RequireRecordingAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        return await CanCorrectAsync(userId, file, cancellationToken).ConfigureAwait(false) ? file : throw new ForbiddenException();
    }

    private async Task PublishAsync(Guid? update, CancellationToken cancellationToken)
    {
        if (update is { } id)
        {
            await messaging.DispatchAsync(id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Asks for the text. When it exists, or somebody has asked already, nothing new is sent.</summary>
    public async Task<TranscriptView> StartAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await RequireRecordingAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false) is { } known && (known.Text is not null || known.Job is { IsUnfinished: true }))
        {
            return known;
        }

        var choice = await FindAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false);
        if (choice is { VoiceNotes: not null, Recordings: not null })
        {
            throw Refused(choice.VoiceNotes);
        }

        var seconds = 0;
        var lengthy = FileTypes.KindOf(file.ContentType) == FileKind.Video || file.Size > MaxBytes;
        if (!lengthy)
        {
            var audio = await attachments.ReadSentAsync(attachmentId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("attachment_not_found");
            seconds = AudioLength.SecondsOf(audio, file.ContentType);

            // A few seconds more, because recorders do not stop at once. Without a length in the file, its size decides.
            lengthy = (AudioLength.Measure(audio, file.ContentType) ?? 0) > MaxSeconds + 5;
        }

        switch (lengthy ? choice.Recordings : choice.VoiceNotes)
        {
            case null:
                break;
            case "ai_off" when lengthy && FileTypes.KindOf(file.ContentType) == FileKind.Audio:
                throw new RequestValidationException("file", "ai_voice_note_too_long");
            case "ai_off" when !lengthy:
                throw new ConflictException("ai_voice_notes_off");
            case var reason:
                throw Refused(reason);
        }

        var (conversation, _) = await conversations.RequireAccessAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false);
        var organizationId = conversation.OrganizationId!.Value;
        var job = lengthy
            ? AiJob.Recording(Guid.CreateVersion7(), organizationId, userId, attachmentId, file.ContentType, seconds,
                await store.FindForAttachmentAsync(attachmentId, cancellationToken).ConfigureAwait(false), time.GetUtcNow())
            : AiJob.VoiceNote(Guid.CreateVersion7(), organizationId, userId, attachmentId, file.ContentType, seconds, time.GetUtcNow());
        await store.AddForAttachmentAsync(job, cancellationToken).ConfigureAwait(false); // Somebody else may have been faster: then theirs is shown.
        return await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Only for whoever asked; others may be waiting for the same text.</summary>
    public async Task<TranscriptView> CancelAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await RequireRecordingAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (await store.FindForAttachmentAsync(attachmentId, cancellationToken).ConfigureAwait(false) is { IsUnfinished: true, Kind: not AiJobKind.MeetingNotes } job)
        {
            if (job.UserId != userId)
            {
                throw new ForbiddenException();
            }

            await store.CancelAsync(job.Id, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(userId, file, cancellationToken).ConfigureAwait(false);
    }

    // ---- For the worker ---

    /// <summary>Null when the message is gone. <c>ai_off</c> when owners no longer allow it.</summary>
    internal async Task<byte[]?> ReadAsync(AiJob job, CancellationToken cancellationToken)
    {
        if (!(await ai.FindAllowedSpeechAsync(job.OrganizationId, cancellationToken).ConfigureAwait(false)).VoiceNotes)
        {
            throw new ConflictException("ai_off");
        }

        try
        {
            return await attachments.ReadSentAsync(job.AttachmentId!.Value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException)
        {
            throw new DependencyUnavailableException(StorageUnavailable);
        }
    }

    internal const string StorageUnavailable = "attachment_storage_unavailable";

    /// <summary>Saves the text and shows it to everybody in the conversation. False when the job is no longer this worker's, or the message is gone.</summary>
    internal async Task<bool> FinishAsync(AiJob job, Guid leaseToken, string text, CancellationToken cancellationToken)
    {
        if (await store.FinishTranscriptAsync(job, leaseToken, new StoredTranscript(text, null), time.GetUtcNow(), PublishRetry, cancellationToken).ConfigureAwait(false) is not { } update)
        {
            return false;
        }

        await messaging.DispatchAsync(update, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static Exception Refused(string reason) => reason == MessageTranslationService.NotAllowed ? new ForbiddenException() : new ConflictException(reason);

    internal async Task<Attachment> RequireRecordingAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await attachments.AuthorizeReadAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (!file.IsLinked)
        {
            throw new ResourceNotFoundException("attachment_not_found");
        }

        return FileTypes.KindOf(file.ContentType) is FileKind.Audio or FileKind.Video ? file : throw new RequestValidationException("file", "ai_audio_invalid");
    }

    private async Task<TranscriptView> ViewAsync(Guid userId, Attachment file, CancellationToken cancellationToken)
    {
        // The job first: when it finishes in between, the text is there.
        var job = await store.FindForAttachmentAsync(file.Id, cancellationToken).ConfigureAwait(false);
        if (await store.FindTranscriptAsync(file.Id, cancellationToken).ConfigureAwait(false) is not { } transcript)
        {
            return new TranscriptView(null, job, job is { IsUnfinished: true } && job.UserId == userId);
        }

        var people = new[] { transcript.CorrectedByUserId, transcript.ApprovedByUserId }.OfType<Guid>().Distinct().ToList();
        var names = people.Count == 0 ? null : await directory.GetSummariesAsync(people, cancellationToken).ConfigureAwait(false);
        (UserSummary?, DateTimeOffset)? Done(Guid? by, DateTimeOffset? at) => by is { } id && at is { } when ? (names?.GetValueOrDefault(id), when) : null;
        return new TranscriptView(transcript.Text, null, false, RecordingService.ReadLines(transcript.Lines), new TranscriptReview(
            transcript.Revision, await CanCorrectAsync(userId, file, cancellationToken).ConfigureAwait(false),
            Done(transcript.CorrectedByUserId, transcript.CorrectedAtUtc), Done(transcript.ApprovedByUserId, transcript.ApprovedAtUtc)));
    }
}
