using System.Globalization;
using Audorix.Ruentis.Api.Ai;
using Audorix.Ruentis.Api.Identity;
using Audorix.Ruentis.Api.Modules;
using Audorix.Ruentis.Application.Ai;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Translation;
using Audorix.Ruentis.Application.Users;
using Audorix.Ruentis.Contracts.V1.Ai;
using Audorix.Ruentis.Contracts.V1.Conversations;
using Audorix.Ruentis.Domain.Ai;
using Audorix.Ruentis.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace Audorix.Ruentis.Api.Endpoints;

/// <summary>An organization's AI providers, and translating messages (Phase 88, ADR-052).</summary>
internal static class AiEndpoints
{
    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder v1)
    {
        var settings = v1.MapGroup("/organizations/{organizationId:guid}/ai/translation").RequireAuthorization().WithTags("AI");
        MapCapability(settings, AiCapability.Translation, "translation", "a short translation");

        settings.MapPut("/support", async (Guid organizationId, SetSupportTranslationRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetSupportCasesAsync(userId, organizationId, request.Enabled, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Translation, ct)));
        }).WithSummary("Has support cases translated both ways, or not (owners). Off at first, also when translation is on.");

        // Phase 91: speech-to-text, and trying it with a short recording.
        var speech = v1.MapGroup("/organizations/{organizationId:guid}/ai/speech").RequireAuthorization().WithTags("AI");
        MapCapability(speech, AiCapability.Speech, "speech-to-text", "the text of one second of silence");
        speech.MapGet("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.FindTrialAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("The caller's newest try-out: waiting, running, or its result (owners). It is erased after 24 hours.");
        speech.MapPost("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToTrial(await MultipartUpload.ReadFileAsync(http, AiJobService.MaxTrialBytes,
                (_, type, content) => service.StartTrialAsync(http.User.RequireUserId(), organizationId, type, content, ct), ct, "ai_audio_too_long"))))
            .WithSummary("Has a recording of up to one minute turned into text in the background (owners). Field file: WebM, Ogg, MP4 or WAV audio. Replaces the last try-out.");
        speech.MapPost("/trial/{jobId:guid}/cancel", async (Guid organizationId, Guid jobId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.CancelTrialAsync(http.User.RequireUserId(), organizationId, jobId, ct))))
            .WithSummary("Stops a waiting or running try-out and erases the recording.");
        speech.MapPost("/trial/{jobId:guid}/retry", async (Guid organizationId, Guid jobId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.RetryTrialAsync(http.User.RequireUserId(), organizationId, jobId, ct))))
            .WithSummary("Tries a failed one again with the same recording.");
        speech.MapDelete("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
        {
            await service.RemoveTrialAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Erases the caller's try-out with its recording and result.");

        // Phase 92: voice notes of conversations, for everybody who can read them.
        speech.MapPut("/voice-notes", async (Guid organizationId, SetVoiceNotesRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetVoiceNotesAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Speech, ct)));
        }).WithSummary("Lets members have voice notes turned into text, or not (owners). Off at first, also when speech-to-text is on.");

        // Phase 93: long recordings and videos.
        speech.MapPut("/recordings", async (Guid organizationId, SetRecordingsRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetRecordingsAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Speech, ct)));
        }).WithSummary("Lets members have audio of more than five minutes and videos turned into text, or not (owners). Off at first.");

        // Phase 175: used by optional modules. Phase 95: and for meeting notes.
        var assistants = v1.MapGroup("/organizations/{organizationId:guid}/ai/assistants").RequireAuthorization().WithTags("AI");
        assistants.MapPut("/meeting-notes", async (Guid organizationId, SetMeetingNotesRequest request, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetMeetingNotesAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Assistants, ct), modules));
        }).WithSummary("Lets members have meeting notes written from the transcript of a recording, or not (owners). Off at first.");
        assistants.MapPut("/support-help", async (Guid organizationId, SetSupportHelpRequest request, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetSupportHelpAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Assistants, ct), modules));
        }).WithSummary("Lets people who answer support cases have a summary, a reply or a handoff note drafted, or not (owners). Off at first.");
        assistants.MapPut("/support-reports", async (Guid organizationId, SetSupportReportsRequest request, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetSupportReportsAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Assistants, ct), modules));
        }).WithSummary("Lets people in support have the topics of the cases they see found, or not (owners). Off at first: each report sends the beginning of up to 500 cases.");
        assistants.MapPut("/website-agent", async (Guid organizationId, SetWebsiteAgentRequest request, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetWebsiteAgentAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Assistants, ct), modules));
        }).WithSummary("Lets the organization's AI assistant work in the website chats it is chosen for, or not (owners). Off at first: what visitors write there goes to the provider.");
        MapCapability(assistants,
            AiCapability.Assistants, "assistants", "a short answer of a fixed form");
        MapCapability(v1.MapGroup("/organizations/{organizationId:guid}/ai/embeddings").RequireAuthorization().WithTags("AI"),
            AiCapability.Embeddings, "search by meaning", "the embedding of one word");

        v1.MapGet("/conversations/{conversationId:guid}/transcription", async (Guid conversationId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
        {
            var found = await service.FindAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new TranscriptionAvailabilityResponse(found.VoiceNotes is null, found.VoiceNotes, ToReceiver(found.Provider), found.Recordings is null, found.CanCorrect));
        }).RequireAuthorization().WithTags("Attachments").WithSummary("Whether the caller can have voice notes, and long recordings, of the conversation turned into text, and who would receive them.");
        var transcript = v1.MapGroup("/attachments/{attachmentId:guid}/transcript").RequireAuthorization().WithTags("Attachments");
        transcript.MapGet("", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.GetAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("The text of a recording, or how far it is. Messages contain the text of voice notes as well; for long recordings they say that there is one.");
        transcript.MapPost("", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToTranscript(await service.StartAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Has audio or the sound of a video turned into text in the background, once for everybody who can read the message. Also tries again after a failure; a long recording goes on where it stopped.");
        transcript.MapPost("/cancel", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.CancelAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Stops it, for whoever asked.");
        transcript.MapPut("", async (Guid attachmentId, CorrectTranscriptRequest request, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.CorrectAsync(http.User.RequireUserId(), attachmentId, request.Revision, request.Text, request.Lines, request.Approve, ct))))
            .WithSummary("Corrects the text, for everybody: whoever sent the recording, managers of the group or channel, and in support conversations whoever answers there. The earlier text is not kept.");
        transcript.MapPut("/approval", async (Guid attachmentId, ApproveTranscriptRequest request, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.ApproveAsync(http.User.RequireUserId(), attachmentId, request.Revision, request.Approved, ct))))
            .WithSummary("Approves the text or takes that back, for whoever may correct it. Search finds approved texts only.");

        // Phase 97: drafts for people who answer a support case. Nothing here sends or saves.
        var help = v1.MapGroup("/support/conversations/{conversationId:guid}/help").RequireAuthorization().WithTags("Support");
        help.MapGet("", async (Guid conversationId, HttpContext http, SupportHelpService service, CancellationToken ct) =>
        {
            var (found, answers) = await service.FindAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new SupportHelpAvailabilityResponse(found.Reason, ToReceiver(found.Provider), answers));
        }).WithSummary("Whether the caller can have texts drafted by AI in this case, and who would receive it.");
        help.MapPost("", async (Guid conversationId, DraftSupportHelpRequest request, HttpContext http, SupportHelpService service, CancellationToken ct) =>
        {
            var kind = request.Kind switch
            {
                "summary" => SupportHelpKind.Summary,
                "reply" => SupportHelpKind.Reply,
                "handoff" => SupportHelpKind.Handoff,
                "answer" => SupportHelpKind.Answer,
                _ => throw new RequestValidationException("kind", "value_invalid"),
            };
            var draft = await service.DraftAsync(http.User.RequireUserId(), conversationId, kind, request.Language, ct);
            return TypedResults.Ok(new SupportHelpResponse(draft.Text, draft.Partial,
                draft.Answer?.Sources.Select(s => new AnswerSourceResponse(KnowledgeSetup.Name(s.Kind), s.Title, s.Link, s.Quote)).ToList(), draft.Answer?.Missing));
        }).WithSummary("Drafts a summary, a reply, a handoff note or an answer from the approved knowledge. Takes up to a minute. The text is only returned: it is not saved, and the customer gets nothing. Internal notes are not used for a reply or an answer.");

        // Phase 101: what the AI assistant of a website chat proposes. Only these addresses let it say something an AI wrote.
        var proposal = v1.MapGroup("/support/conversations/{conversationId:guid}/proposal").RequireAuthorization().WithTags("Support");
        proposal.MapGet("", async (Guid conversationId, HttpContext http, WebsiteAgentService service, CancellationToken ct) =>
        {
            var view = await service.GetAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new ProposedAnswersResponse(view.Proposes, view.Answer is not { } a ? null : new ProposedAnswerResponse(a.Id, a.Text, a.Missing,
                view.Sources.Select(s => new AnswerSourceResponse(KnowledgeSetup.Name(s.Kind), s.Title, s.Link, s.Quote)).ToList(), new DateTimeOffset(a.CreatedAtTicks, TimeSpan.Zero))));
        }).WithSummary("The answer the AI assistant proposes to the visitor's last message, if there is one. The visitor does not see it.");
        proposal.MapPost("/{answerId:guid}/approve", async (Guid conversationId, Guid answerId, ApproveAnswerRequest request, HttpContext http, WebsiteAgentService service, CancellationToken ct) =>
        {
            await service.ApproveAsync(http.User.RequireUserId(), conversationId, answerId, request.Text, ct);
            return TypedResults.NoContent();
        }).WithSummary("Releases the answer: the assistant sends it to the visitor, labelled as AI. With text, in the caller's words.");
        proposal.MapDelete("/{answerId:guid}", async (Guid conversationId, Guid answerId, HttpContext http, WebsiteAgentService service, CancellationToken ct) =>
        {
            await service.DismissAsync(http.User.RequireUserId(), conversationId, answerId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Throws the proposed answer away. The assistant goes on with the visitor's next message.");

        // Phase 95: notes of a recorded meeting.
        var notes = v1.MapGroup("/attachments/{attachmentId:guid}/notes").RequireAuthorization().WithTags("Attachments");
        notes.MapGet("", async (Guid attachmentId, HttpContext http, MeetingNotesService service, CancellationToken ct) =>
            TypedResults.Ok(ToNotes(await service.GetAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Meeting notes of a recording: shared ones for everybody who can read the message, a draft for those who may correct it.");
        notes.MapPost("", async (Guid attachmentId, HttpContext http, MeetingNotesService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToNotes(await service.StartAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Has a draft written from the transcript in the background. Nothing is shared. Also tries again after a failure.");
        notes.MapPost("/cancel", async (Guid attachmentId, HttpContext http, MeetingNotesService service, CancellationToken ct) =>
            TypedResults.Ok(ToNotes(await service.CancelAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Stops it, for whoever asked.");
        notes.MapPut("", async (Guid attachmentId, SaveMeetingNotesRequest request, HttpContext http, MeetingNotesService service, CancellationToken ct) =>
            TypedResults.Ok(ToNotes(await service.SaveAsync(http.User.RequireUserId(), attachmentId, request.Revision,
                new MeetingNotes(ToItems(request.Summary), ToItems(request.Decisions), ToItems(request.Tasks)), request.Share, ct))))
            .WithSummary("Saves corrected notes, as a draft or for everybody who can read the message. The earlier notes are not kept.");
        notes.MapDelete("", async (Guid attachmentId, int revision, HttpContext http, MeetingNotesService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), attachmentId, revision, ct);
            return TypedResults.NoContent();
        }).WithSummary("Deletes a draft. Shared notes have to be taken back first.");

        // Phase 89: members of an organization need no permission; the service decides.
        var conversations = v1.MapGroup("/conversations/{conversationId:guid}").RequireAuthorization().WithTags("Messages");
        conversations.MapGet("/translation", async (Guid conversationId, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(ToAvailability(await service.FindAsync(http.User.RequireUserId(), conversationId, await HasPermissionAsync(http, authorization), ct))))
            .WithSummary("Whether messages of the conversation can be translated, who would receive their text, and whether the caller has it translated automatically.");
        conversations.MapPut("/translation", async (
            Guid conversationId, SetAutomaticTranslationRequest request, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(ToAvailability(await service.SetAutomaticAsync(http.User.RequireUserId(), conversationId, request.Automatic, await HasPermissionAsync(http, authorization), ct))))
            .WithSummary("Automatic translation of the conversation for the caller only. The apps ask for the messages that come into view.");
        conversations.MapPost("/messages/{messageId:guid}/translate", async (
            Guid conversationId, Guid messageId, TranslateMessageRequest request, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
        {
            var result = await service.TranslateAsync(http.User.RequireUserId(), conversationId, messageId, request.TargetLanguage, await HasPermissionAsync(http, authorization), ct);
            return TypedResults.Ok(new TranslateMessageResponse(result.Text, result.Language));
        }).WithSummary("Translates a message the caller can read. The message is not changed; the translation is kept until it is edited or deleted.");

        // Phase 90: support cases, for the team only.
        conversations.MapPost("/customer-language/recognize", async (Guid conversationId, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new SupportTranslationResponse(await service.RecognizeAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("Asks the AI provider which language the customer writes in, unless it is known. Null when that is not clear.");
        conversations.MapPut("/customer-language", async (Guid conversationId, SetCustomerLanguageRequest request, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new SupportTranslationResponse(await service.SetCustomerLanguageAsync(http.User.RequireUserId(), conversationId, request.Language, ct))))
            .WithSummary("Corrects the customer's language.");
        conversations.MapPost("/translate-text", async (Guid conversationId, TranslateTextRequest request, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new TranslateMessageResponse(await service.TranslateTextAsync(http.User.RequireUserId(), conversationId, request.Text, request.TargetLanguage, ct),
                MessageTranslationService.RequireLanguage(request.TargetLanguage))))
            .WithSummary("Translates a reply before it is sent, or a translation back to check it. Nothing is sent to the customer or saved.");
        conversations.MapGet("/originals", async (Guid conversationId, HttpContext http, Application.Conversations.ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListOriginalRepliesAsync(http.User.RequireUserId(), conversationId, ct)).Select(o => new OriginalReplyResponse(o.MessageId, o.Text)).ToList()))
            .WithSummary("What agents wrote before their replies were translated and sent (the newest 500).");
        return v1;
    }

    /// <summary>The settings every capability has: who receives something, and how much.</summary>
    private static void MapCapability(RouteGroupBuilder group, AiCapability capability, string name, string test)
    {
        group.MapGet("", async (Guid organizationId, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), organizationId, capability, ct), modules)))
            .WithSummary($"The organization's provider for {name}, its limit and usage, without the key (owners and administrators).");
        group.MapPut("", async (Guid organizationId, SetAiCapabilityRequest request, HttpContext http, AiService service, ModuleCatalog modules, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            var limit = capability == AiCapability.Speech ? Math.Clamp(request.MonthlyMinuteLimit ?? 0, 0, AiSetting.MaxMinutes + 1) * 60 : request.MonthlyTokenLimit ?? 0;
            await (request.Source switch
            {
                "own" => service.UseOwnAsync(userId, organizationId, capability, request.Provider, request.Endpoint, request.Model, request.Key, limit, ct),
                "shared" => service.UseSharedAsync(userId, organizationId, capability, limit, ct),
                _ => throw new RequestValidationException("source", "choice_invalid"),
            });
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, capability, ct), modules));
        }).WithSummary($"Switches {name} on (owners). An own provider is asked for {test} before it is saved.");
        group.MapDelete("", async (Guid organizationId, HttpContext http, AiService service, CancellationToken ct) =>
        {
            await service.SwitchOffAsync(http.User.RequireUserId(), organizationId, capability, ct);
            return TypedResults.NoContent();
        }).WithSummary($"Switches {name} off, removes the key and stops waiting jobs (owners). Usage stays.");
    }

    private static SpeechTrialResponse ToTrial(AiJob? job) => new(job is null ? null : new AiJobResponse(
        job.Id, job.State.ToString().ToLowerInvariant(), job.AudioSeconds, job.Attempts, AiJobService.MaxAttempts, At(job.RequestedTicks),
        job is { State: AiJobState.Waiting, Attempts: > 0 } ? At(job.AvailableTicks) : null, job.FinishedTicks > 0 ? At(job.FinishedTicks) : null, job.ErrorCode, job.Result));

    private static TranscriptResponse ToTranscript(TranscriptView view) => view switch
    {
        { Text: { } text } => new("done", text, null, null, false, null, view.Lines?.Select(l => new TranscriptLineResponse(l.Start, l.End, l.Text, l.Speaker, l.Section)).ToList(),
            view.Review is { } review ? new TranscriptReviewResponse(review.Revision, review.CanCorrect, ToMark(review.Corrected), ToMark(review.Approved)) : null),
        { Job: { } job } => new(job.State.ToString().ToLowerInvariant(), null, job.ErrorCode, job is { State: AiJobState.Waiting, Attempts: > 0 } ? At(job.AvailableTicks) : null, view.CanCancel,
            job is { Kind: AiJobKind.Recording } ? job.Progress : null),
        _ => new("none", null, null, null, false),
    };

    private static MeetingNotesResponse ToNotes(MeetingNotesView view) => new(
        view.Notes is not null ? "done" : view.Job?.State.ToString().ToLowerInvariant() ?? "none", view.Job?.ErrorCode,
        view.Job is { State: AiJobState.Waiting, Attempts: > 0 } job ? At(job.AvailableTicks) : null, view.CanCancel,
        view.Notes is null && view.Reason is null, ToReceiver(view.Provider), view.CanEdit, view.Revision,
        ToItems(view.Notes?.Summary), ToItems(view.Notes?.Decisions), ToItems(view.Notes?.Tasks), ToMark(view.Edited), ToMark(view.Shared));

    private static List<NoteItemContract>? ToItems(IReadOnlyList<NoteItem>? items) => items?.Select(i => new NoteItemContract(i.Text, i.Moments, i.Who)).ToList();

    private static List<NoteItem> ToItems(IReadOnlyList<NoteItemContract>? items) => items?.Select(i => new NoteItem(i?.Text ?? string.Empty, i?.Moments ?? [], i?.Who)).ToList() ?? [];

    private static TranscriptMarkResponse? ToMark((UserSummary? By, DateTimeOffset At)? mark) =>
        mark is { } done ? new(done.By is null ? null : OrganizationEndpoints.ToUser(done.By), done.At) : null;

    private static DateTimeOffset At(long ticks) => new(ticks, TimeSpan.Zero);

    private static async Task<bool> HasPermissionAsync(HttpContext http, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(http.User, http, Permissions.MessagesTranslate)).Succeeded;

    private static TranslationAvailabilityResponse ToAvailability(TranslationState state) =>
        new(state.Provider.Reason is null, state.Provider.Reason, ToReceiver(state.Provider.Provider), state.Automatic,
            state.Support ? new SupportTranslationResponse(state.CustomerLanguage) : null);

    private static AiCapabilityResponse ToResponse(AiCapabilityView view, ModuleCatalog? modules = null)
    {
        var setting = view.Setting;
        var own = setting?.Source == AiSource.Own;
        var receiver = setting switch
        {
            null => null,
            { Source: AiSource.Shared } => ToReceiver(view.Shared),
            _ => ToReceiver(setting.Provider!, new Uri(setting.Endpoint!), shared: false),
        };
        var speech = view.Capability == AiCapability.Speech;
        var usage = view.Usage.Select(u => speech
            ? new AiUsageResponse(Month(u.Month), 0, 0, u.Requests, u.InputTokens)
            : new AiUsageResponse(Month(u.Month), u.InputTokens, u.OutputTokens, u.Requests)).ToList();
        if (view.Usage.All(u => u.Month != view.Month))
        {
            usage.Insert(0, new AiUsageResponse(Month(view.Month), 0, 0, 0));
        }

        var usedBy = modules?.Working.SelectMany(m => m.AiUses.Where(u => u.Function == AiFunctions.Of(view.Capability)).Select(u => new AiUseResponse(m.Name, ModuleRules.Text(u.Purpose)))).ToList();
        return new AiCapabilityResponse(view.Capability.ToString().ToLowerInvariant(), setting is null ? "off" : own ? "own" : "shared", view.CanChange, setting?.Provider, setting?.Endpoint, setting?.Model,
            setting?.ProtectedKey is not null, speech ? null : setting?.MonthlyTokenLimit, receiver, ToReceiver(view.Shared),
            setting?.Source == AiSource.Shared && view.Shared is null ? "ai_not_offered" : setting?.ErrorCode, usage, setting?.SupportCases == true,
            speech ? setting?.MonthlyTokenLimit / 60 : null, setting?.VoiceNotes == true, usedBy is { Count: > 0 } ? usedBy : null, setting?.Recordings == true, setting?.MeetingNotes == true, setting?.SupportHelp == true, setting?.SupportReports == true, setting?.WebsiteAgent == true);
    }

    internal static AiReceiverResponse? ToReceiver(AiTextProvider? provider) =>
        provider is null ? null : ToReceiver(provider.Provider, provider.Endpoint, !provider.ChosenByOrganization);

    private static AiReceiverResponse ToReceiver(string provider, Uri endpoint, bool shared)
    {
        var local = AiAddress.IsLocal(endpoint);
        return new AiReceiverResponse(provider, local ? null : endpoint.Host, local, shared);
    }

    private static string Month(int month) => string.Create(CultureInfo.InvariantCulture, $"{month / 100:0000}-{month % 100:00}");
}
