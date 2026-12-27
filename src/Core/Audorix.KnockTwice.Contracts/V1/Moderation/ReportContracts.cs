using Audorix.KnockTwice.Contracts.V1.Users;

namespace Audorix.KnockTwice.Contracts.V1.Moderation;

/// <param name="ConversationId">Where it was seen; required with a message.</param>
/// <param name="MessageId">The message; null to report a person.</param>
/// <param name="UserId">The person; ignored with a message (its author is reported).</param>
/// <param name="Reason"><c>spam</c>, <c>harassment</c>, <c>hate</c>, <c>violence</c>, <c>sexual</c> or <c>other</c>.</param>
/// <param name="Comment">For the reviewers, at most 1000 characters.</param>
public sealed record CreateReportRequest(Guid? ConversationId, Guid? MessageId, Guid? UserId, string? Reason, string? Comment = null);

/// <param name="Message">The reported message as it was; null when a person was reported.</param>
/// <param name="Reporter">Null once the account is gone.</param>
/// <param name="ConversationTitle">Name of the group or channel it was made from; null for direct chats.</param>
public sealed record ReportResponse(
    Guid Id, string Reason, string? Comment, DateTimeOffset CreatedAtUtc, UserSummaryResponse? Reporter, UserSummaryResponse? Reported,
    Guid? OrganizationId, string? OrganizationName, string? ConversationTitle, ReportedMessageResponse? Message,
    bool CanDeleteMessage, bool CanRemoveMember, bool CanDisableAccount,
    bool MessageDeleted, bool MemberRemoved, bool AccountDisabled,
    DateTimeOffset? ClosedAtUtc, UserSummaryResponse? ClosedBy, string? CloseNote);

public sealed record ReportedMessageResponse(string? Body, IReadOnlyList<string> Files, DateTimeOffset SentAtUtc);

/// <param name="Open">Open reports in this place, whichever list was asked for.</param>
public sealed record ReportPageResponse(IReadOnlyList<ReportResponse> Items, int Total, int Open);

public sealed record CloseReportRequest(string? Note);

/// <summary>Open reports waiting for the caller. Organizations without any are left out.</summary>
public sealed record OpenReportsResponse(int Installation, IReadOnlyList<OrganizationOpenReportsResponse> Organizations);

public sealed record OrganizationOpenReportsResponse(Guid OrganizationId, int Open);
