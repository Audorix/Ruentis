using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Conversations;

/// <summary>
/// Website conversations that begin with an assistant (Phase 176, ADR-077). It answers until the
/// visitor asks for a person, it gives up, or somebody of the team writes or takes the case. Then it
/// leaves for good, and the case waits for people like any other.
/// </summary>
public sealed partial class ConversationService
{
    /// <summary>Hands the case over to people and tells them. False when no assistant answered it.</summary>
    /// <param name="keepProposing">A supervised assistant stays and proposes answers to the team (Phase 101).</param>
    public async Task<bool> HandOverToPeopleAsync(Guid conversationId, CancellationToken cancellationToken, bool keepProposing = false)
    {
        Conversation? updated = null;
        await MutateAsync(async () =>
        {
            updated = null;
            if (await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) is not { } tracked
                || (tracked.AssistantUserId is null && (keepProposing || tracked.SupervisedAssistantId is null)))
            {
                return;
            }

            var now = time.GetUtcNow();
            if (!keepProposing || !tracked.LetAssistantPropose(now))
            {
                await EndAssistantAsync(tracked, now, cancellationToken).ConfigureAwait(false);
            }

            if (tracked.SetSupportStatus(SupportStatus.Open))
            {
                store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), tracked, ConversationEventKind.StatusChanged, tracked.CreatedByUserId, null, "open", now));
            }

            // Nobody was told about the messages so far.
            await store.QueueMessageAlertAsync(conversationId, tracked.CreatedByUserId, cancellationToken).ConfigureAwait(false);
            updated = tracked;
        }, cancellationToken).ConfigureAwait(false);

        if (updated is null)
        {
            return false;
        }

        await NotifySupportAsync(updated, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>The assistant leaves, in the same save as what the caller changes. From then on it can no longer write.</summary>
    internal async Task EndAssistantAsync(Conversation conversation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if ((conversation.AssistantUserId ?? conversation.SupervisedAssistantId) is not { } assistant)
        {
            return;
        }

        if (conversation.SupervisedAssistantId is not null)
        {
            await store.RemoveProposedAnswerAsync(conversation.Id, cancellationToken).ConfigureAwait(false);
        }

        conversation.EndAssistant(now);
        if (await store.FindParticipantAsync(conversation.Id, assistant, cancellationToken).ConfigureAwait(false) is { IsActive: true } participant)
        {
            participant.Leave(now);
            store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), conversation, ConversationEventKind.MemberLeft, assistant, assistant, null, now));
        }
    }
}
