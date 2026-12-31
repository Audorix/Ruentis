namespace Audorix.Ruentis.Domain.Conversations;

/// <summary>
/// A visitor's message that an assistant still has to answer (Phase 176); at most one row for each
/// conversation. It is stored with the message, so an answer is not lost when a server stops, and
/// leased while a server works on it.
/// </summary>
public sealed class AssistantTurn
{
    private AssistantTurn(Guid conversationId, long sequence, long enqueuedTicks)
    {
        ConversationId = conversationId;
        Sequence = sequence;
        EnqueuedTicks = enqueuedTicks;
    }

    public Guid ConversationId { get; private set; }

    /// <summary>The newest message to answer; earlier ones are answered with it.</summary>
    public long Sequence { get; private set; }

    public long EnqueuedTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public long LeaseUntilTicks { get; private set; }

    public static AssistantTurn Create(Guid conversationId, long sequence, DateTimeOffset nowUtc) => new(conversationId, sequence, nowUtc.UtcTicks);

    public void Extend(long sequence) => Sequence = Math.Max(Sequence, sequence);
}
