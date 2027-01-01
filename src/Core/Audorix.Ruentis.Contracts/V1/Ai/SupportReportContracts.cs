namespace Audorix.Ruentis.Contracts.V1.Ai;

/// <param name="Report">The caller's own; null when there is none.</param>
/// <param name="Reason">Why there cannot be a new one now, as an error code.</param>
/// <param name="CanTag">The caller may make topics tags.</param>
public sealed record SupportReportsResponse(SupportReportResponse? Report, string? Reason, AiReceiverResponse? Receiver, bool CanTag);

/// <param name="State"><c>running</c>, <c>done</c> or <c>stopped</c>.</param>
/// <param name="Total">Cases to sort, the period before included.</param>
/// <param name="Partial">There were more cases than a report can have: these are the newest ones.</param>
/// <param name="Cases">In the period, as far as the caller may see them now.</param>
/// <param name="Before">In the period before; null when that cannot be compared.</param>
/// <param name="Other">Cases of the period without a topic.</param>
/// <param name="Error">Why it was given up.</param>
public sealed record SupportReportResponse(
    string State, int Days, DateTimeOffset StartedAtUtc, string Model, int Total, int Sorted, bool Partial, int Cases, int? Before, int Other, IReadOnlyList<SupportTopicResponse> Topics, string? Error);

/// <param name="About">What these customers want, written by AI. Null when a case of the report was deleted or the caller cannot see it any more.</param>
/// <param name="Untagged">Cases of the period that can get the topic as a tag.</param>
/// <param name="Newest">The newest cases of the period, at most 20.</param>
public sealed record SupportTopicResponse(string Topic, string? About, int Cases, int? Before, int Untagged, IReadOnlyList<SupportTopicCaseResponse> Newest);

public sealed record SupportTopicCaseResponse(Guid ConversationId, long? CaseNumber, string? Subject);

/// <param name="Days">1 to 90.</param>
/// <param name="Language">For topics and descriptions.</param>
public sealed record StartSupportReportRequest(int Days, string? Language = null);

public sealed record TagSupportTopicRequest(string? Topic);

/// <param name="Cases">How many got the tag.</param>
public sealed record TagSupportTopicResponse(int Cases);

public sealed record SetSupportReportsRequest(bool Allowed);
