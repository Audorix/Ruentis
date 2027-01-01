using Audorix.Ruentis.Domain.Organizations;

namespace Audorix.Ruentis.Domain.Attachments;

/// <summary>
/// Notes of a meeting, made from the transcript of its recording (Phase 95). The AI writes a draft that only those see who may
/// correct the transcript. Everybody who can read the message sees the notes after one of them has shared them. They go with the
/// transcript, and so with the message.
/// </summary>
public sealed class RecordingNotes
{
    private RecordingNotes(Guid attachmentId, Guid conversationId, Guid messageId)
    {
        AttachmentId = attachmentId;
        ConversationId = conversationId;
        MessageId = messageId;
    }

    public Guid AttachmentId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid MessageId { get; private set; }

    /// <summary>As JSON. Null after the draft was deleted: the row stays so that <see cref="Revision"/> never goes back.</summary>
    public string? Content { get; private set; }

    /// <summary>Goes up with every change, so nobody overwrites or shares what they have not seen.</summary>
    public int Revision { get; private set; }

    public DateTimeOffset WrittenAtUtc { get; private set; }

    public Guid? EditedByUserId { get; private set; }

    public DateTimeOffset? EditedAtUtc { get; private set; }

    public Guid? SharedByUserId { get; private set; }

    public DateTimeOffset? SharedAtUtc { get; private set; }

    /// <summary>Once shared, messages tell about later changes too. Before, nobody else learns that there is a draft.</summary>
    public bool WasShared { get; private set; }

    public static RecordingNotes For(AttachmentTranscript transcript)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        return new(transcript.AttachmentId, transcript.ConversationId, transcript.MessageId);
    }

    /// <summary>The draft of the AI. Never in place of notes that exist.</summary>
    public void Write(string content, DateTimeOffset nowUtc)
    {
        if (Content is not null)
        {
            throw new InvalidOperationException("There are notes already.");
        }

        (Content, WrittenAtUtc) = (content, Require.Utc(nowUtc));
        (EditedByUserId, EditedAtUtc) = (null, null);
        Revision++;
    }

    public void Save(string content, bool shared, Guid userId, DateTimeOffset nowUtc)
    {
        var (edited, sharing) = (content != Content, shared != SharedAtUtc is not null);
        if (edited)
        {
            (Content, EditedByUserId, EditedAtUtc) = (content, Require.Id(userId), Require.Utc(nowUtc));
        }

        if (sharing)
        {
            SharedByUserId = shared ? Require.Id(userId) : null;
            SharedAtUtc = shared ? Require.Utc(nowUtc) : null;
            WasShared |= shared;
        }

        if (edited || sharing)
        {
            Revision++;
        }
    }

    public void Delete()
    {
        (Content, EditedByUserId, EditedAtUtc, SharedByUserId, SharedAtUtc) = (null, null, null, null, null);
        Revision++;
    }
}
