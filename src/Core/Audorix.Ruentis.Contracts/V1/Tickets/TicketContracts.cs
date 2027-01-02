namespace Audorix.Ruentis.Contracts.V1.Tickets;

/// <summary>An organization's connection to its ticketing system (Phase 86).</summary>
/// <param name="Account">The Zendesk subdomain; null when there is no connection.</param>
/// <param name="Fields">What may be sent besides subject, summary, agent and link: <c>priority</c>, <c>tags</c>, <c>customerName</c>, <c>customerEmail</c>.</param>
/// <param name="Error">Why statuses could not be read the last time.</param>
public sealed record TicketSystemResponse(string Provider, string? Account, string? ClientId, IReadOnlyList<string> Fields, string? Error);

/// <param name="ClientSecret">Not needed again for the same account and client.</param>
public sealed record SetTicketSystemRequest(string? Account, string? ClientId, string? ClientSecret, IReadOnlyList<string>? Fields);

/// <param name="Available">The caller can create or link a ticket.</param>
/// <param name="CanManage">The caller can change the case, and so also unlink its ticket.</param>
/// <param name="CanUpdate">The caller can send an update to the ticket now (Phase 103).</param>
/// <param name="Update">An approved update that the ticket does not have yet.</param>
public sealed record CaseTicketResponse(bool Available, bool CanManage, string? Provider, ExternalTicketResponse? Ticket, bool CanUpdate, TicketUpdateResponse? Update);

/// <param name="Error">Null while an attempt is running.</param>
/// <param name="NextAttemptAtUtc">Null when there is none.</param>
public sealed record TicketUpdateResponse(string? ApprovedBy, DateTimeOffset ApprovedAtUtc, string? Error, DateTimeOffset? NextAttemptAtUtc);

/// <param name="State"><c>creating</c> or <c>linked</c>.</param>
/// <param name="Status">In the ticketing system: <c>new</c>, <c>open</c>, <c>pending</c>, <c>hold</c>, <c>solved</c>, <c>closed</c>, <c>missing</c> or <c>unknown</c>.</param>
/// <param name="Updated">False when it belongs to an earlier connection: the status is not read any more.</param>
/// <param name="Error">While creating: why the last attempt failed.</param>
/// <param name="NextAttemptAtUtc">While creating: null when there is none.</param>
/// <param name="ApprovedBy">Who created or linked it.</param>
/// <param name="UpdateSentAtUtc">When an update from here arrived the last time.</param>
public sealed record ExternalTicketResponse(
    string State, string? Number, string? Url, string? Status, bool Updated, DateTimeOffset? CheckedAtUtc, string? Error, DateTimeOffset? NextAttemptAtUtc,
    string? ApprovedBy, DateTimeOffset? UpdateSentAtUtc);

public sealed record TicketFieldResponse(string Name, string Value);

/// <param name="Fields">Sent along: <c>source</c> (case, agent and link), and what administrators approved.</param>
public sealed record TicketDraftResponse(string Subject, string Summary, IReadOnlyList<TicketFieldResponse> Fields);

/// <param name="Category">Written into the ticket's text, at most 60 characters. Optional.</param>
public sealed record CreateTicketRequest(string? Subject, string? Summary, string? Category = null);

/// <param name="Language">Of the caller, such as <c>en</c>: the draft is written in it.</param>
public sealed record SuggestTicketRequest(string? Language);

/// <param name="Subject">Null for an update of an existing ticket, like the category.</param>
/// <param name="Partial">The case is so long that only its newest part was used.</param>
public sealed record TicketSuggestionResponse(string? Subject, string? Category, string Summary, bool Partial);

public sealed record UpdateTicketRequest(string? Text);

/// <summary>Something approved that the ticketing system has not confirmed yet (Phase 103).</summary>
/// <param name="Kind"><c>create</c> or <c>update</c>.</param>
/// <param name="Error">Null while an attempt is running.</param>
/// <param name="NextAttemptAtUtc">Null when there is none: a person has to decide.</param>
public sealed record TicketActionResponse(
    Guid ConversationId, long? CaseNumber, string Kind, string? ApprovedBy, DateTimeOffset ApprovedAtUtc, string? Error, DateTimeOffset? NextAttemptAtUtc);

/// <param name="Reference">The ticket's number or address.</param>
public sealed record LinkTicketRequest(string? Reference);
