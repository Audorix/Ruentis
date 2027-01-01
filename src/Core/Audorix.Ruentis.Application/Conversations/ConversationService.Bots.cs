using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Conversations;

/// <summary>Bots in conversations (Phase 170, ADR-073).</summary>
public sealed partial class ConversationService
{
    /// <summary>The organization of a group or channel the person manages. Bots are nowhere else but in direct chats.</summary>
    internal async Task<Guid> RequireBotRoomAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) is { Type: ConversationType.Channel })
        {
            var channel = await RequireManagerOfAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
            RequireNotArchived(channel);
            return channel.OrganizationId!.Value;
        }

        var (conversation, me) = await RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        conversation.RequireGroup();
        RequirePermission(me, ConversationPermission.ManageMembers);
        return conversation.OrganizationId ?? throw new ConflictException("bots_need_organization");
    }

    /// <summary>The caller checked the person and the bot. History starts at the entry recording the addition.</summary>
    internal async Task AddBotAsync(Guid userId, Guid conversationId, Guid botUserId, CancellationToken cancellationToken)
    {
        Conversation? updated = null;
        await MutateAsync(async () =>
        {
            var conversation = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
            var previous = await store.FindParticipantAsync(conversationId, botUserId, cancellationToken).ConfigureAwait(false);
            if (previous is { IsActive: true })
            {
                throw new ConflictException("already_participant");
            }

            if (conversation.Type == ConversationType.Group
                && (await store.ListActiveParticipantsAsync(conversationId, cancellationToken).ConfigureAwait(false)).Count >= settings.Value.MaxGroupParticipants)
            {
                throw new ConflictException("too_many_participants");
            }

            var now = time.GetUtcNow();
            var added = ConversationEvent.Record(Guid.CreateVersion7(now), conversation, ConversationEventKind.MemberAdded, userId, botUserId, null, now);
            store.Add(added);
            if (previous is not null)
            {
                previous.Rejoin(ParticipantRole.Member, added.Sequence, now);
            }
            else
            {
                store.Add(ConversationParticipant.JoinBot(Guid.CreateVersion7(now), conversationId, botUserId, added.Sequence, now));
            }

            updated = conversation;
        }, cancellationToken).ConfigureAwait(false);

        await NotifyParticipantsAsync(updated!, "members", [], cancellationToken).ConfigureAwait(false);
    }

    internal Task RemoveBotAsync(Guid actorUserId, IReadOnlyList<Guid> conversationIds, Guid botUserId, CancellationToken cancellationToken) =>
        RemoveFromConversationsAsync(actorUserId, conversationIds, botUserId, cancellationToken);

    /// <summary>A note an AI assistant leaves for the team (Phase 96). The caller checked that it may. The same id again returns the first one.</summary>
    internal async Task<SupportNote> AddAssistantNoteAsync(Guid botUserId, Guid conversationId, Guid noteId, string? body, CancellationToken cancellationToken)
    {
        var known = (await store.ListSupportNotesAsync(conversationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(n => n.Id == noteId);
        if (known is not null)
        {
            return known;
        }

        var conversation = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
        var note = SupportNote.Create(noteId, conversation, botUserId, body, time.GetUtcNow());
        store.Add(note);
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        await NotifyStaffAsync(conversation, cancellationToken).ConfigureAwait(false);
        return note;
    }

    /// <summary>
    /// While a message is being saved: a bot that was removed or paused since the request began does
    /// not get it through any more.
    /// </summary>
    internal async Task RequireStillAllowedAsync(ConversationParticipant me, CancellationToken cancellationToken)
    {
        if (me.IsBot && !await MayUseAsBotAsync(me, cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException(NotFound);
        }
    }

    /// <summary>Whether a person can (still) have a direct chat with this bot. A paused one gets the messages later.</summary>
    internal async Task<bool> MayChatWithBotAsync(Guid botUserId, Guid? organizationId, CancellationToken cancellationToken) =>
        organizationId is { } org && bots is not null
        && await bots.FindByUserAsync(botUserId, cancellationToken).ConfigureAwait(false) is { DirectChats: true, State: not Domain.Integrations.BotState.Withdrawn } bot
        && bot.OrganizationId == org;

    private async Task<bool> MayUseAsBotAsync(ConversationParticipant participant, CancellationToken cancellationToken) =>
        bots is not null && await bots.MayUseAsync(participant.UserId, participant.ConversationId, cancellationToken).ConfigureAwait(false);
}
