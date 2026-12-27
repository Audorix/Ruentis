using System.Text.Json;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Moderation;

public enum ReportReason
{
    Spam = 1,
    Harassment = 2,
    Hate = 3,
    Violence = 4,
    Sexual = 5,
    Other = 6,
}

/// <summary>
/// Somebody reported a message or a person (Phase 131, ADR-057). The report keeps its own copy of
/// the message, so reviewers see what was reported after it is edited or deleted; the copy goes
/// with the report, a while after it was closed. People are plain ids, not foreign keys: a report
/// outlives the account it is about.
/// </summary>
public sealed class AbuseReport
{
    public const int CommentMaxLength = 1000;
    public const int NoteMaxLength = 1000;

    private AbuseReport(Guid id, Guid reporterId, Guid reportedUserId, ReportReason reason, long createdTicks)
    {
        Id = id;
        ReporterId = reporterId;
        ReportedUserId = reportedUserId;
        Reason = reason;
        CreatedTicks = createdTicks;
    }

    public Guid Id { get; private set; }

    public Guid ReporterId { get; private set; }

    public Guid ReportedUserId { get; private set; }

    /// <summary>The organization whose owners and administrators review it; null for personal chats.</summary>
    public Guid? OrganizationId { get; private set; }

    /// <summary>Whether the installation's administrators review it (as well).</summary>
    public bool ForInstallation { get; private set; }

    public ReportReason Reason { get; private set; }

    public string? Comment { get; private set; }

    /// <summary>The conversation the report was made from, when there was one.</summary>
    public Guid? ConversationId { get; private set; }

    /// <summary>The reported message; null when a person was reported.</summary>
    public Guid? MessageId { get; private set; }

    public string? MessageBody { get; private set; }

    /// <summary>Names of the message's files and linked documents, as a JSON list.</summary>
    public string? MessageFilesJson { get; private set; }

    public long? MessageSentTicks { get; private set; }

    public IReadOnlyList<string> MessageFiles => MessageFilesJson is null ? [] : JsonSerializer.Deserialize<List<string>>(MessageFilesJson) ?? [];

    public long CreatedTicks { get; private set; }

    /// <summary>When a reviewer closed it; null while it is open.</summary>
    public long? ClosedTicks { get; private set; }

    public Guid? ClosedByUserId { get; private set; }

    public string? CloseNote { get; private set; }

    /// <summary>What reviewers did about it.</summary>
    public bool MessageDeleted { get; private set; }

    public bool MemberRemoved { get; private set; }

    public bool AccountDisabled { get; private set; }

    public bool IsOpen => ClosedTicks is null;

    public static AbuseReport Create(
        Guid id, Guid reporterId, Guid reportedUserId, Guid? organizationId, bool forInstallation, ReportReason reason, string? comment, Guid? conversationId, DateTimeOffset nowUtc)
    {
        if (reporterId == reportedUserId)
        {
            throw new DomainRuleException("cannot_report_self", "Nobody can report themselves.");
        }

        return new(Require.Id(id), Require.Id(reporterId), Require.Id(reportedUserId), reason, Require.Utc(nowUtc).UtcTicks)
        {
            OrganizationId = organizationId,
            ForInstallation = forInstallation || organizationId is null,
            Comment = Text(comment, CommentMaxLength, "report_comment_too_long"),
            ConversationId = conversationId,
        };
    }

    public void CopyMessage(Guid messageId, string? body, IReadOnlyList<string> files, DateTimeOffset sentAtUtc)
    {
        MessageId = Require.Id(messageId);
        MessageBody = body;
        MessageFilesJson = files.Count == 0 ? null : JsonSerializer.Serialize(files);
        MessageSentTicks = sentAtUtc.UtcTicks;
    }

    public void RecordMessageDeleted() => MessageDeleted = true;

    public void RecordMemberRemoved() => MemberRemoved = true;

    public void RecordAccountDisabled() => AccountDisabled = true;

    public void Close(Guid reviewerId, string? note, DateTimeOffset nowUtc)
    {
        RequireOpen();
        CloseNote = Text(note, NoteMaxLength, "report_note_too_long");
        ClosedByUserId = Require.Id(reviewerId);
        ClosedTicks = Require.Utc(nowUtc).UtcTicks;
    }

    public void RequireOpen()
    {
        if (!IsOpen)
        {
            throw new DomainRuleException("report_closed", "The report is closed.");
        }
    }

    private static string? Text(string? value, int maximum, string code)
    {
        var text = value?.Trim();
        if (text?.Length > maximum)
        {
            throw new DomainRuleException(code, $"At most {maximum} characters.");
        }

        return string.IsNullOrEmpty(text) ? null : text;
    }
}
