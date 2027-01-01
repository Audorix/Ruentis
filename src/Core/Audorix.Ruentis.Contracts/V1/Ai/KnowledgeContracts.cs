namespace Audorix.Ruentis.Contracts.V1.Ai;

// Approved knowledge (Phase 98): what AI answers may be based on.

/// <param name="Kind"><c>question</c>, <c>page</c> or <c>document</c>.</param>
/// <param name="Title">For a question, the question.</param>
/// <param name="Address">Of a page.</param>
/// <param name="FileName">Of a document. Only its text is kept.</param>
/// <param name="InUse">False for a page that is gone, or could not be read for a week: no answer uses it until it can be read again.</param>
/// <param name="ApprovedBy">Who added it or last changed it. Null when the account was deleted.</param>
/// <param name="ChangedAtUtc">When the text last changed, also when a page changed by itself.</param>
/// <param name="CheckedAtUtc">When a page was last read.</param>
/// <param name="Problem">Why a page could not be read the last time, for example <c>knowledge_page_gone</c>.</param>
public sealed record KnowledgeSourceResponse(
    Guid Id, string Kind, string Title, string? Address, string? FileName, bool InUse, string? ApprovedBy, DateTimeOffset ApprovedAtUtc, DateTimeOffset ChangedAtUtc,
    DateTimeOffset? CheckedAtUtc, string? Problem);

/// <param name="Text">What answers may be based on.</param>
public sealed record KnowledgeTextResponse(Guid Id, string Title, string Text);

/// <param name="Question">At most 300 characters.</param>
/// <param name="Answer">At most 100,000 characters.</param>
public sealed record AddKnowledgeQuestionRequest(string? Question, string? Answer);

/// <param name="Address">A public web page that opens without signing in, with https.</param>
/// <param name="Title">Empty: the page's own title.</param>
public sealed record AddKnowledgePageRequest(string? Address, string? Title = null);

/// <param name="Answer">Only for a question. The text of pages and documents comes from there.</param>
public sealed record ChangeKnowledgeRequest(string? Title, string? Answer = null);

// ---- For an AI assistant ---

public sealed record BotKnowledgeResponse(IReadOnlyList<BotKnowledgeItemResponse> Items);

/// <param name="Kind"><c>question</c>, <c>page</c> or <c>document</c>.</param>
/// <param name="Link">The address of a page, to name as the source.</param>
/// <param name="ChangedAtUtc">Read the text again when this changed.</param>
public sealed record BotKnowledgeItemResponse(Guid Id, string Kind, string Title, string? Link, DateTimeOffset ChangedAtUtc);

public sealed record BotKnowledgeTextResponse(Guid Id, string Kind, string Title, string? Link, DateTimeOffset ChangedAtUtc, string Text);

// ---- Test questions (Phase 99) ---

/// <param name="Reason">Why the questions cannot be asked now, as an error code; null when they can.</param>
/// <param name="Receiver">Who would receive the questions and the approved knowledge.</param>
/// <param name="Runs">The last 10, newest first.</param>
public sealed record KnowledgeTestsResponse(
    IReadOnlyList<KnowledgeTestQuestionResponse> Questions, IReadOnlyList<KnowledgeTestRunResponse> Runs, string? Reason, AiReceiverResponse? Receiver);

/// <param name="Expected">What the answer has to say. Null: the knowledge has no answer, and saying so is right.</param>
public sealed record KnowledgeTestQuestionResponse(Guid Id, string Question, string? Expected);

/// <param name="State"><c>running</c>, <c>done</c> or <c>stopped</c>: cancelled or given up before every question was asked.</param>
/// <param name="Model">Of the provider at that time.</param>
/// <param name="Sources">How many sources were in use when it started.</param>
/// <param name="Asked">How many of the questions have a result.</param>
/// <param name="Failed">Questions without a usable answer from the provider.</param>
/// <param name="Error">Why it was given up.</param>
public sealed record KnowledgeTestRunResponse(
    Guid Id, string State, DateTimeOffset StartedAtUtc, string Model, int Sources, int Total, int Asked, int Right, int Failed, string? Error);

/// <param name="Verdict"><c>waiting</c>, <c>right</c>, <c>wrong</c>, <c>notFound</c> (an answer was expected), <c>unexpected</c> (there should be none) or <c>failed</c>.</param>
/// <param name="Before">The verdict for the same question in the run before.</param>
/// <param name="Answer">Null when none was found, or when it was erased.</param>
/// <param name="Reason">Why, in words.</param>
/// <param name="Error">Why it failed, as an error code.</param>
/// <param name="Erased">A source of the answer was withdrawn, so the answer was deleted.</param>
public sealed record KnowledgeTestResultResponse(string Question, string? Expected, string Verdict, string? Before, string? Answer, string? Reason, string? Error, bool Erased);

/// <param name="Question">At most 1,000 characters.</param>
/// <param name="Expected">At most 2,000 characters. Empty: there should be no answer.</param>
public sealed record SaveKnowledgeTestRequest(string? Question, string? Expected = null);

/// <param name="Language">For the reasons, for example <c>es</c>.</param>
public sealed record StartKnowledgeTestRequest(string? Language = null);
