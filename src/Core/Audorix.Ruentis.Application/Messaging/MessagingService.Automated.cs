using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Conversations;
using Audorix.Ruentis.Domain.Conversations;

namespace Audorix.Ruentis.Application.Messaging;

public sealed partial class MessagingService
{
    /// <summary>
    /// Posts another system's message in a channel (Phase 169). The sender takes no part in the
    /// channel; the caller checked that it may post there. <c>@everyone</c> and names in the text
    /// stay text: another system cannot reach people who muted the channel. The same
    /// <paramref name="clientMessageId"/> again returns the first message.
    /// </summary>
    internal async Task<(ConversationEvent Message, bool Created)> PostAutomatedAsync(
        Guid senderUserId, Guid conversationId, string text, CancellationToken cancellationToken, string? clientMessageId = null)
    {
        var options = settings.Value;
        var key = clientMessageId?.Trim();
        for (var attempt = 1; ; attempt++)
        {
            var conversation = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) is { Type: ConversationType.Channel } channel
                ? channel
                : throw new ResourceNotFoundException("channel_not_found");
            if (!string.IsNullOrEmpty(key) && await store.FindMessageByClientIdAsync(conversationId, senderUserId, key, cancellationToken).ConfigureAwait(false) is { } original)
            {
                return original.IsSameSend(text, null, options.MaxLength, false) ? (original, false) : throw new ConflictException("idempotency_conflict");
            }

            ConversationService.RequireNotArchived(conversation);
            ConversationEvent entry;
            OutboxMessage outbox;
            var saved = false;
            await using (var appendLock = await store.LockForAppendAsync(conversation, cancellationToken).ConfigureAwait(false))
            {
                var now = time.GetUtcNow();
                var id = Guid.CreateVersion7(now);
                entry = ConversationEvent.Post(id, conversation, senderUserId, string.IsNullOrEmpty(key) ? id.ToString("N") : key, text, null, options.MaxLength, now);
                entry.MarkAutomated();
                outbox = OutboxMessage.Create(Guid.CreateVersion7(now), entry, OutboxMessage.MessageCreated, now, options.OutboxRetryDelay);
                store.Add(entry);
                store.Add(outbox);
                if (await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    await store.RestorePersonalArchivesAsync(entry, [], cancellationToken).ConfigureAwait(false);
                    await appendLock.CommitAsync(cancellationToken).ConfigureAwait(false);
                    saved = true;
                }
            }

            if (saved)
            {
                var view = await conversations.DescribeNewAsync(entry, hasFiles: false, hasMentions: false, cancellationToken).ConfigureAwait(false);
                await PublishNowAsync(outbox, entry, view, silent: false, cancellationToken).ConfigureAwait(false);
                return (entry, true);
            }

            if (attempt == SaveAttempts)
            {
                throw new ConflictException("conflict");
            }

            await Task.Delay(ConflictBackoff(attempt), cancellationToken).ConfigureAwait(false);
        }
    }
}
