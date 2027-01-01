using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Domain.Attachments;

/// <summary>
/// What is said in a voice note (Phase 92) or a long recording (Phase 93), written down by the organization's provider because
/// somebody asked. Everybody who can read the message sees it; it goes with the message. Since Phase 94 people can correct it, and
/// approve it, which lets search find it.
/// </summary>
public sealed class AttachmentTranscript
{
    private AttachmentTranscript(Guid attachmentId, Guid conversationId, Guid messageId, string text, string? lines, DateTimeOffset createdAtUtc)
    {
        AttachmentId = attachmentId;
        ConversationId = conversationId;
        MessageId = messageId;
        Text = text;
        Lines = lines;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid AttachmentId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid MessageId { get; private set; }

    /// <summary>Empty when nobody speaks.</summary>
    public string Text { get; private set; }

    /// <summary>For a long recording: the text with its times, as JSON. Messages then only say that there is a text.</summary>
    public string? Lines { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>Goes up with every change, so nobody overwrites or approves what they have not seen.</summary>
    public int Revision { get; private set; } = 1;

    public Guid? CorrectedByUserId { get; private set; }

    public DateTimeOffset? CorrectedAtUtc { get; private set; }

    public Guid? ApprovedByUserId { get; private set; }

    public DateTimeOffset? ApprovedAtUtc { get; private set; }

    /// <summary>The earlier text is not kept: it may be corrected because of what it should not say. An approval was for that text, so it ends.</summary>
    public void Correct(string text, string? lines, Guid userId, DateTimeOffset nowUtc)
    {
        if (text == Text && lines == Lines)
        {
            return;
        }

        (Text, Lines) = (text, lines);
        (CorrectedByUserId, CorrectedAtUtc) = (Require.Id(userId), Require.Utc(nowUtc));
        (ApprovedByUserId, ApprovedAtUtc) = (null, null);
        Revision++;
    }

    public void SetApproved(bool approved, Guid userId, DateTimeOffset nowUtc)
    {
        if (approved == ApprovedAtUtc is not null)
        {
            return;
        }

        ApprovedByUserId = approved ? Require.Id(userId) : null;
        ApprovedAtUtc = approved ? Require.Utc(nowUtc) : null;
        Revision++;
    }

    public static AttachmentTranscript Of(Guid attachmentId, Guid conversationId, Guid messageId, string text, string? lines, DateTimeOffset nowUtc) =>
        new(Require.Id(attachmentId), Require.Id(conversationId), Require.Id(messageId), text, lines, Require.Utc(nowUtc));
}
