using Audorix.Ruentis.Contracts.V1.Users;

namespace Audorix.Ruentis.Contracts.V1.Ai;

/// <summary>What an organization's AI settings say for one capability (Phase 88). Never contains the key.</summary>
/// <param name="Capability"><c>translation</c>, <c>speech</c>, <c>assistants</c> or <c>embeddings</c>.</param>
/// <param name="Source"><c>off</c>, <c>own</c> or <c>shared</c>.</param>
/// <param name="CanChange">Only owners can.</param>
/// <param name="Provider">For an own provider: <c>OpenAICompatible</c> or <c>Anthropic</c>.</param>
/// <param name="HasKey">A key is saved.</param>
/// <param name="Receiver">Who receives the text; null while it is off or cannot be used.</param>
/// <param name="Offered">The installation's provider, when its administrators offer it.</param>
/// <param name="Error">Why the last request failed.</param>
/// <param name="Usage">The current month first, then earlier months with usage.</param>
/// <param name="SupportCases">Support cases are translated both ways (Phase 90).</param>
/// <param name="MonthlyMinuteLimit">For <c>speech</c>, instead of the limit in tokens.</param>
/// <param name="VoiceNotes">For <c>speech</c>: members may have voice notes turned into text (Phase 92).</param>
/// <param name="UsedBy">For <c>assistants</c> and <c>embeddings</c>: the optional modules that use it, and what for (Phase 175).</param>
/// <param name="Recordings">For <c>speech</c>: members may have long recordings and videos turned into text (Phase 93).</param>
/// <param name="MeetingNotes">For <c>assistants</c>: people may have meeting notes written from a transcript (Phase 95).</param>
/// <param name="SupportHelp">For <c>assistants</c>: people who answer support cases may have texts drafted (Phase 97).</param>
/// <param name="SupportReports">For <c>assistants</c>: people in support may have the topics of their cases found (Phase 100).</param>
/// <param name="WebsiteAgent">For <c>assistants</c>: the organization's AI assistant may work in its website chats (Phase 101).</param>
public sealed record AiCapabilityResponse(
    string Capability,
    string Source,
    bool CanChange,
    string? Provider,
    string? Endpoint,
    string? Model,
    bool HasKey,
    long? MonthlyTokenLimit,
    AiReceiverResponse? Receiver,
    AiReceiverResponse? Offered,
    string? Error,
    IReadOnlyList<AiUsageResponse> Usage,
    bool SupportCases = false,
    long? MonthlyMinuteLimit = null,
    bool VoiceNotes = false,
    IReadOnlyList<AiUseResponse>? UsedBy = null,
    bool Recordings = false,
    bool MeetingNotes = false,
    bool SupportHelp = false,
    bool SupportReports = false,
    bool WebsiteAgent = false);

/// <param name="Name">Of the module.</param>
/// <param name="Purpose">What it uses AI for, in the language of the request.</param>
public sealed record AiUseResponse(string Name, string Purpose);

/// <param name="Provider"><c>OpenAICompatible</c>, <c>Ollama</c> or <c>Anthropic</c>.</param>
/// <param name="Host">The server that receives the text; null inside the installation's own network.</param>
/// <param name="Local">The text stays in the installation's own network.</param>
public sealed record AiReceiverResponse(string Provider, string? Host, bool Local, bool Shared);

/// <param name="Month">For example <c>2026-12</c> (UTC).</param>
/// <param name="AudioSeconds">For <c>speech</c>, instead of tokens.</param>
public sealed record AiUsageResponse(string Month, long InputTokens, long OutputTokens, long Requests, long AudioSeconds = 0);

/// <param name="Source"><c>own</c> or <c>shared</c>. The next four are for an own provider.</param>
/// <param name="Endpoint">Not needed for <c>Anthropic</c>.</param>
/// <param name="Key">Not needed again for the same provider at the same address.</param>
public sealed record SetAiCapabilityRequest(string? Source, string? Provider, string? Endpoint, string? Model, string? Key, long? MonthlyTokenLimit, long? MonthlyMinuteLimit = null);

/// <summary>An owner's try-out of speech-to-text (Phase 91); null when there is none.</summary>
public sealed record SpeechTrialResponse(AiJobResponse? Trial);

/// <summary>Work that waits for an AI provider.</summary>
/// <param name="State"><c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="NextAttemptAt">While it waits after a failed attempt.</param>
/// <param name="Error">Why the last attempt failed, or why it was stopped (<c>ai_off</c>).</param>
/// <param name="Text">What was said. Empty when nobody speaks.</param>
public sealed record AiJobResponse(
    Guid Id, string State, int AudioSeconds, int Attempts, int MaxAttempts, DateTimeOffset RequestedAt, DateTimeOffset? NextAttemptAt, DateTimeOffset? FinishedAt, string? Error, string? Text);

public sealed record SetVoiceNotesRequest(bool Allowed);

public sealed record SetRecordingsRequest(bool Allowed);

public sealed record SetMeetingNotesRequest(bool Allowed);

public sealed record SetSupportHelpRequest(bool Allowed);

/// <param name="Reason">Why texts cannot be drafted now, as an error code; null when they can.</param>
/// <param name="Receiver">Who would receive the case.</param>
/// <param name="Answers">There is approved knowledge, so <c>answer</c> is possible (Phase 99).</param>
public sealed record SupportHelpAvailabilityResponse(string? Reason, AiReceiverResponse? Receiver, bool Answers = false);

/// <param name="Kind"><c>summary</c>, <c>reply</c>, <c>handoff</c> or <c>answer</c>: a reply that uses only the approved knowledge.</param>
/// <param name="Language">For texts to the team, for example <c>es</c>. A reply is in the customer's language.</param>
public sealed record DraftSupportHelpRequest(string? Kind, string? Language = null);

/// <param name="Text">A draft. It is not saved and was not sent to anybody. Empty when the approved knowledge has no answer.</param>
/// <param name="Partial">Only the newest part of a long case was used.</param>
/// <param name="Sources">For <c>answer</c>: what it is based on. The links are in the text already.</param>
/// <param name="Missing">For <c>answer</c>: what the customer asked that the approved knowledge does not say.</param>
public sealed record SupportHelpResponse(string Text, bool Partial, IReadOnlyList<AnswerSourceResponse>? Sources = null, string? Missing = null);

/// <param name="Kind"><c>question</c>, <c>page</c> or <c>document</c>.</param>
/// <param name="Link">Of a web page.</param>
/// <param name="Quote">Words of the source that support the answer. They were found in it.</param>
public sealed record AnswerSourceResponse(string Kind, string Title, string? Link, string Quote);

/// <summary>Notes of a recorded meeting (Phase 95).</summary>
/// <param name="State"><c>none</c>, <c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>. Drafts are <c>none</c> for everybody who cannot edit them.</param>
/// <param name="CanWrite">The caller can have a draft written now; <paramref name="Receiver"/> then gets the transcript.</param>
/// <param name="CanEdit">The caller may correct and share them: whoever sent the recording, and managers of the group or channel.</param>
/// <param name="Revision">Send it with every change. When it is no longer the current one, the answer is 409 <c>notes_changed</c>.</param>
/// <param name="Edited">Who changed them last; null while they are what the AI wrote.</param>
/// <param name="Shared">Null for a draft.</param>
public sealed record MeetingNotesResponse(
    string State, string? Error, DateTimeOffset? NextAttemptAt, bool CanCancel, bool CanWrite, AiReceiverResponse? Receiver, bool CanEdit, int Revision,
    IReadOnlyList<NoteItemContract>? Summary, IReadOnlyList<NoteItemContract>? Decisions, IReadOnlyList<NoteItemContract>? Tasks,
    TranscriptMarkResponse? Edited, TranscriptMarkResponse? Shared);

/// <param name="Moments">Where in the recording it was said, in seconds: up to three.</param>
/// <param name="Who">For an action item, in words.</param>
public sealed record NoteItemContract(string Text, IReadOnlyList<double>? Moments = null, string? Who = null);

/// <param name="Share">For everybody who can read the message. False saves a draft, or takes shared notes back.</param>
public sealed record SaveMeetingNotesRequest(
    int Revision, IReadOnlyList<NoteItemContract>? Summary, IReadOnlyList<NoteItemContract>? Decisions, IReadOnlyList<NoteItemContract>? Tasks, bool Share);

/// <summary>Whether the caller can have voice notes of a conversation turned into text (Phase 92).</summary>
/// <param name="Available">Audio of up to five minutes.</param>
/// <param name="Reason">When not: an error code such as <c>ai_off</c> or <c>ai_limit_reached</c>, or <c>ai_not_allowed</c>.</param>
/// <param name="Receiver">Who receives the recordings.</param>
/// <param name="Recordings">Longer audio, and videos (Phase 93). A decision of its own.</param>
/// <param name="CanCorrect">The caller may correct and approve the texts of everybody's recordings here (Phase 94), not only of their own.</param>
public sealed record TranscriptionAvailabilityResponse(bool Available, string? Reason, AiReceiverResponse? Receiver, bool Recordings = false, bool CanCorrect = false);

/// <summary>A voice note (Phase 92) or a long recording (Phase 93) as text.</summary>
/// <param name="State"><c>none</c>, <c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="Text">When it is done; empty when nobody speaks.</param>
/// <param name="NextAttemptAt">While it waits after a failed attempt.</param>
/// <param name="CanCancel">Only whoever asked can.</param>
/// <param name="Progress">For a long recording, while it is not done: percent.</param>
/// <param name="Lines">For a long recording, when it is done.</param>
/// <param name="Review">When it is done (Phase 94).</param>
public sealed record TranscriptResponse(
    string State, string? Text, string? Error, DateTimeOffset? NextAttemptAt, bool CanCancel, int? Progress = null, IReadOnlyList<TranscriptLineResponse>? Lines = null,
    TranscriptReviewResponse? Review = null);

/// <summary>What people did with the text.</summary>
/// <param name="Revision">Send it with a correction or an approval. When it is no longer the current one, the answer is 409 <c>transcript_changed</c>.</param>
/// <param name="CanCorrect">The caller may correct and approve it.</param>
/// <param name="Corrected">The last correction; null while it is what the AI wrote.</param>
/// <param name="Approved">Null when nobody approved it as it is now. Search finds approved texts only.</param>
public sealed record TranscriptReviewResponse(int Revision, bool CanCorrect, TranscriptMarkResponse? Corrected, TranscriptMarkResponse? Approved);

/// <param name="By">Null when the account is gone.</param>
public sealed record TranscriptMarkResponse(UserSummaryResponse? By, DateTimeOffset At);

/// <param name="Text">For a voice note: the whole text.</param>
/// <param name="Lines">For a long recording: the texts of all its lines, in their order. A line with an empty text is removed.</param>
/// <param name="Approve">Also approves it.</param>
public sealed record CorrectTranscriptRequest(int Revision, string? Text = null, IReadOnlyList<string>? Lines = null, bool Approve = false);

/// <param name="Approved">False takes an approval back.</param>
public sealed record ApproveTranscriptRequest(int Revision, bool Approved);

/// <param name="Start">In seconds from the beginning of the recording.</param>
/// <param name="Speaker">Who speaks, as far as the provider tells people apart: for example <c>A</c>. Not a name.</param>
/// <param name="Section">With speakers: they are told apart within a section. The same letter in another one may be somebody else.</param>
public sealed record TranscriptLineResponse(double Start, double End, string Text, string? Speaker, int? Section);

/// <summary>Whether messages of a conversation can be translated.</summary>
/// <param name="Reason">When not: an error code such as <c>ai_off</c> or <c>ai_limit_reached</c>, or <c>ai_not_allowed</c>.</param>
/// <param name="Automatic">The caller has the conversation translated as they read it (Phase 89).</param>
/// <param name="Support">Null everywhere else.</param>
public sealed record TranslationAvailabilityResponse(bool Available, string? Reason, AiReceiverResponse? Receiver, bool Automatic = false, SupportTranslationResponse? Support = null);

/// <summary>In a support case of an organization that has cases translated (Phase 90).</summary>
/// <param name="CustomerLanguage">Null until it is recognized or chosen.</param>
public sealed record SupportTranslationResponse(string? CustomerLanguage);

public sealed record SetSupportTranslationRequest(bool Enabled);

public sealed record SetCustomerLanguageRequest(string? Language);

public sealed record TranslateTextRequest(string? Text, string? TargetLanguage);

/// <summary>What the agent wrote before it was translated and sent.</summary>
public sealed record OriginalReplyResponse(Guid MessageId, string Text);

public sealed record SetAutomaticTranslationRequest(bool Automatic);
