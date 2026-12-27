import type { ConversationEntryResponse, ConversationSummaryResponse, ReactionResponse } from '@contracts';

/** The emoji offered first; any other emoji someone used can be added from its chip. */
export const quickEmoji = ['👍', '❤️', '😂', '😮', '😢', '🎉'] as const;

/** Who may pin for everyone, as on the web: both people in a direct chat, owners and administrators elsewhere. */
export function canPinIn(conversation: Pick<ConversationSummaryResponse, 'type' | 'myRole'> | null | undefined): boolean {
  if (!conversation || conversation.type === 'website') return false;
  if (conversation.type === 'direct') return true;
  return conversation.myRole === 'owner' || conversation.myRole === 'administrator';
}

type Place = Pick<ConversationSummaryResponse, 'type' | 'myRole'> | null | undefined;
type Written = Pick<ConversationEntryResponse, 'actor' | 'createdAtUtc' | 'deletedAtUtc'>;

/** Matches the server's default (Messaging:EditWindow); the server enforces the real value. */
const editWindowMs = 15 * 60 * 1000;

/** Phase 132: your own message, for a short time after sending it. */
export const canEdit = (entry: Written, userId: string | undefined, now: number) =>
  !!userId && entry.actor?.id === userId && !entry.deletedAtUtc && now - Date.parse(entry.createdAtUtc) < editWindowMs;

/** Your own messages at any time; those of others for owners and administrators of the group or channel. */
export function canDelete(entry: Written, userId: string | undefined, conversation: Place): boolean {
  if (!userId || entry.deletedAtUtc) return false;
  if (entry.actor?.id === userId) return true;
  return (conversation?.type === 'group' || conversation?.type === 'channel') && (conversation.myRole === 'owner' || conversation.myRole === 'administrator');
}

/** How a message looks once it is deleted, until the server's version of it arrives. */
export function asDeleted(entry: ConversationEntryResponse, now: string): ConversationEntryResponse {
  return { ...entry, body: null, deletedAtUtc: now, attachments: null, documents: null, reactions: null, pinned: false };
}

/** Where a message can be forwarded to: not website conversations, nor archived channels (they are read-only). */
export function forwardTargets<T extends Pick<ConversationSummaryResponse, 'type' | 'title' | 'archivedAtUtc'>>(conversations: readonly T[], filter: string): T[] {
  const wanted = fold(filter.trim());
  return conversations.filter((c) => c.type !== 'website' && !c.archivedAtUtc && fold(c.title).includes(wanted));
}
const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

export const hasReacted = (reactions: readonly ReactionResponse[] | null | undefined, emoji: string, userId: string | undefined) =>
  !!userId && !!reactions?.some((r) => r.emoji === emoji && r.userIds.includes(userId));

/** Puts a message's new reactions (from a reaction call or a realtime event) on its entry. */
export function withReactions<T extends { id: string; reactions?: ReactionResponse[] | null }>(entries: readonly T[], messageId: string, reactions: ReactionResponse[]): T[] {
  return entries.map((e) => (e.id === messageId ? { ...e, reactions } : e));
}
