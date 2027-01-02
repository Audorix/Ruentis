namespace Audorix.Ruentis.Contracts.V1.Ai;

public sealed record SetWebsiteAgentRequest(bool Allowed);

/// <summary>What the AI assistant of a website chat proposes to the team (Phase 101).</summary>
/// <param name="Proposes">The assistant takes part in the case, and people have it.</param>
public sealed record ProposedAnswersResponse(bool Proposes, ProposedAnswerResponse? Answer);

/// <param name="Text">Null: the approved knowledge has no answer.</param>
/// <param name="Missing">What the visitor wants to know that the knowledge does not say.</param>
public sealed record ProposedAnswerResponse(Guid Id, string? Text, string? Missing, IReadOnlyList<AnswerSourceResponse> Sources, DateTimeOffset CreatedAtUtc);

/// <param name="Text">In the caller's words; null: as it was proposed.</param>
public sealed record ApproveAnswerRequest(string? Text);
