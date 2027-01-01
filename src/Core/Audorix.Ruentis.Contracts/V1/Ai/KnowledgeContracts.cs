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
