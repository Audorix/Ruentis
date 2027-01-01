using System.Text.Json;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Messaging;
using Audorix.Ruentis.Domain.Ai;

namespace Audorix.Ruentis.Application.Ai;

/// <param name="Start">In seconds from the beginning of the recording.</param>
/// <param name="Speaker">As the provider calls them; null when it does not tell people apart.</param>
/// <param name="Section">The part of the recording the speaker's name belongs to: providers begin with A in every one.</param>
public sealed record TranscriptLine(double Start, double End, string Text, string? Speaker = null, int? Section = null);

/// <summary>
/// Long recordings and videos as text (Phase 93, ADR-084). The sound is sent in parts. Providers that
/// know when something was said get long ones; for the others the parts are short, and the time of a
/// part is the time of its text. What is done is kept, so nothing is paid for twice.
/// </summary>
public sealed class RecordingService(IAiJobStore store, AiService ai, AttachmentService attachments, MessagingService messaging, TimeProvider time)
{
    public const int MaxSeconds = 4 * 60 * 60;

    /// <summary>Also the first part, which shows whether the provider tells times.</summary>
    private const double ShortPart = 30;
    private const double LongPart = 10 * 60;

    /// <summary>Lines of one person are put together up to this length.</summary>
    private const double LineSeconds = 15;

    /// <summary>After this time another long recording may go on.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <param name="At">Where the next part begins.</param>
    /// <param name="Timed">The provider tells times; null before the first part.</param>
    /// <param name="Sections">Parts with speakers so far.</param>
    private sealed record Written(double At, bool? Timed, int Sections, List<TranscriptLine> Lines);

    internal static IReadOnlyList<TranscriptLine>? ReadLines(string? json) => json is null ? null : JsonSerializer.Deserialize<List<TranscriptLine>>(json, Json);

    internal static StoredTranscript WriteLines(List<TranscriptLine> lines) => new(string.Join('\n', lines.Select(l => l.Text)), JsonSerializer.Serialize(lines, Json));

    /// <summary>One turn of a claimed job: to its end, or until others wait.</summary>
    internal async Task<AiJobState?> RunAsync(AiJob job, Guid leaseToken, CancellationToken cancellationToken, CancellationToken stopping)
    {
        var (attempts, saved) = (job.Attempts, job.Result);
        string error;
        try
        {
            if (attempts > AiJobService.MaxAttempts)
            {
                throw new ConflictException(job.ErrorCode ?? "ai_job_interrupted"); // The server stopped every time.
            }

            await using var file = await CopyAsync(job, cancellationToken).ConfigureAwait(false);
            var track = Open(file, job.ContentType);
            var written = (saved is null ? null : JsonSerializer.Deserialize<Written>(saved, Json)) ?? new Written(0, null, 0, []);
            await ai.RequireMinutesAsync(job.OrganizationId, track.Seconds - written.At, cancellationToken).ConfigureAwait(false);
            var began = time.GetUtcNow();
            while (track.Cut(written.At, written.Timed == true ? LongPart : ShortPart) is { } part)
            {
                // Owners may have switched it off; the job then ends, whatever the worker knows.
                await RequireAllowedAsync(job, cancellationToken).ConfigureAwait(false);
                written = Add(written, part, await SendAsync(job, part, written.Timed, cancellationToken).ConfigureAwait(false), isLast: part.End >= track.Seconds - 0.05);
                saved = JsonSerializer.Serialize(written, Json);
                var percent = (int)Math.Clamp(written.At * 100 / track.Seconds, 0, 99);
                if (!await store.SaveProgressAsync(job.Id, leaseToken, saved, percent, (int)Math.Ceiling(track.Seconds), stopping).ConfigureAwait(false))
                {
                    return null;
                }

                attempts = 1;
                var now = time.GetUtcNow();
                if (written.At < track.Seconds - 0.05 && await store.HasOthersWaitingAsync(job.Id, now - began < Turn, now.UtcTicks, cancellationToken).ConfigureAwait(false))
                {
                    return await store.StandBackAsync(job.Id, leaseToken, now.UtcTicks, stopping).ConfigureAwait(false) ? AiJobState.Waiting : null;
                }
            }

            var transcript = WriteLines(written.Lines);
            if (await store.FinishTranscriptAsync(job, leaseToken, transcript, time.GetUtcNow(), VoiceNoteService.PublishRetry, stopping).ConfigureAwait(false) is not { } update)
            {
                return null;
            }

            await messaging.DispatchAsync(update, stopping).ConfigureAwait(false);
            return AiJobState.Done;
        }
        catch (ApplicationRuleException ex)
        {
            error = ex.Code;
        }

        if (AiJobService.WaitAfter(error, attempts) is { } wait)
        {
            await store.RetryLaterAsync(job.Id, leaseToken, error, (time.GetUtcNow() + wait).UtcTicks, stopping).ConfigureAwait(false);
            return AiJobState.Waiting;
        }

        // What is done stays with the job for a day, in case somebody tries again.
        var state = error == "ai_off" ? AiJobState.Cancelled : AiJobState.Failed;
        return await store.FinishAsync(job.Id, leaseToken, state, saved, error, time.GetUtcNow().UtcTicks, stopping).ConfigureAwait(false) ? state : null;
    }

    private async Task<Stream> CopyAsync(AiJob job, CancellationToken cancellationToken)
    {
        await RequireAllowedAsync(job, cancellationToken).ConfigureAwait(false);
        try
        {
            return await attachments.CopySentAsync(job.AttachmentId!.Value, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_audio_invalid");
        }
        catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException)
        {
            throw new DependencyUnavailableException(VoiceNoteService.StorageUnavailable);
        }
    }

    private async Task RequireAllowedAsync(AiJob job, CancellationToken cancellationToken)
    {
        if (!(await ai.FindAllowedSpeechAsync(job.OrganizationId, cancellationToken).ConfigureAwait(false)).Recordings)
        {
            throw new ConflictException("ai_off");
        }
    }

    private static SoundTrack Open(Stream file, string contentType)
    {
        try
        {
            var track = SoundTrack.Open(file, contentType) ?? throw new ConflictException("ai_recording_no_sound");
            return track.Seconds <= MaxSeconds ? track : throw new ConflictException("ai_recording_too_long");
        }
        catch (InvalidDataException)
        {
            throw new ConflictException("ai_audio_invalid");
        }
    }

    private async Task<SpokenText> SendAsync(AiJob job, SoundPart part, bool? timed, CancellationToken cancellationToken)
    {
        var audio = new AiAudio(part.Content, part.ContentType, (int)Math.Ceiling(part.End - part.Start));
        return timed == false
            ? new SpokenText(await ai.TranscribeAsync(job.OrganizationId, audio, cancellationToken).ConfigureAwait(false), null)
            : await ai.TranscribeWithTimesAsync(job.OrganizationId, audio, cancellationToken).ConfigureAwait(false);
    }

    private static Written Add(Written written, SoundPart part, SpokenText spoken, bool isLast)
    {
        if (spoken.Lines is not { } said)
        {
            if (spoken.Text.Length > 0)
            {
                written.Lines.Add(new TranscriptLine(Round(part.Start), Round(part.End), spoken.Text));
            }

            return written with { At = part.End, Timed = written.Timed ?? false };
        }

        // Names of speakers only hold within a part: better one long part from the beginning than a short one before it.
        var speakers = said.Any(l => l.Speaker is not null);
        if (written.Timed is null && speakers && !isLast)
        {
            return written with { Timed = true, At = 0 };
        }

        var (sections, last) = (written.Sections + (speakers ? 1 : 0), (TranscriptLine?)null);
        foreach (var line in said.OrderBy(l => l.Start))
        {
            var start = Round(part.Start + Math.Clamp(line.Start, 0, part.End - part.Start));
            var end = Round(Math.Clamp(part.Start + line.End, start, part.End));
            if (last is not null && last.Speaker == line.Speaker && end - last.Start <= LineSeconds)
            {
                last = last with { End = Math.Max(last.End, end), Text = last.Text + " " + line.Text };
                written.Lines[^1] = last;
            }
            else
            {
                last = new TranscriptLine(start, end, line.Text, line.Speaker, line.Speaker is null ? null : sections);
                written.Lines.Add(last);
            }
        }

        return written with { At = part.End, Timed = true, Sections = sections };
    }

    private static double Round(double seconds) => Math.Round(seconds, 2);
}
