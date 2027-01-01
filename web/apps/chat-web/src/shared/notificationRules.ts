import type { ConversationEntryResponse, ConversationSummaryResponse, QuietHours } from './api/contracts';

/** When a message notifies you, shared by the web and mobile apps. The server applies the same rules to push and email. */

/** Whether a message mentions the user: by name, @everyone, or @here (only online people receive it live). */
export function mentionsUser(entry: ConversationEntryResponse, userId: string): boolean {
  const m = entry.mentions;
  return Boolean(m && (m.userIds.includes(userId) || m.everyone || m.here));
}

/** Whether a new message is worth a notification; `conversation` is undefined when it is not in the list yet. */
export function wantsNotification(
  entry: ConversationEntryResponse,
  conversation: Pick<ConversationSummaryResponse, 'type' | 'muted' | 'notificationLevel'> | undefined,
  userId: string,
  blocked: ReadonlySet<string>,
): boolean {
  if (entry.actor?.id === userId) return false;
  // Phase 131: people you blocked do not notify you (website conversations are work and stay).
  if (conversation?.type !== 'website' && entry.actor && blocked.has(entry.actor.id)) return false;
  const level = conversation?.notificationLevel ?? (conversation?.muted ? 'mentions' : 'all');
  const mentioned = mentionsUser(entry, userId);
  // Levels (Phase 17): "mentions" notifies only when mentioned, "nothing" never.
  if (level === 'nothing' || (level === 'mentions' && !mentioned)) return false;
  // Thread replies kept out of the conversation reach followers by push and email only (ADR-030), unless they mention you.
  return !entry.threadRootId || !!entry.shownInConversation || mentioned;
}

/** Unread messages in conversations that are neither muted nor in your archive, nor with an assistant (Phase 176): the number in the tab title and on the app icon. */
export const unreadTotal = (conversations: readonly ConversationSummaryResponse[]): number =>
  conversations.filter((c) => !c.muted && !c.personallyArchived && !c.assistantAnswers).reduce((sum, c) => sum + c.unreadCount, 0);

/** Minutes after midnight for "HH:mm", or null. */
function minutesOf(time: string): number | null {
  const match = /^(\d{2}):(\d{2})$/.exec(time);
  if (!match) return null;
  const minutes = Number(match[1]) * 60 + Number(match[2]);
  return minutes < 24 * 60 ? minutes : null;
}

/**
 * Phase 66: whether it is the person's quiet hours, read in their saved time zone (the device's
 * if none). A period may run past midnight; the same start and end means never quiet.
 */
export function isQuietNow(quiet: QuietHours | undefined, now: Date = new Date()): boolean {
  if (!quiet?.enabled) return false;
  const start = minutesOf(quiet.start);
  const end = minutesOf(quiet.end);
  if (start === null || end === null || start === end) return false;
  let local: number;
  try {
    const parts = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', ...(quiet.timeZone ? { timeZone: quiet.timeZone } : {}) }).formatToParts(now);
    local = Number(parts.find((p) => p.type === 'hour')?.value) * 60 + Number(parts.find((p) => p.type === 'minute')?.value);
  } catch {
    local = now.getHours() * 60 + now.getMinutes();
  }
  if (Number.isNaN(local)) local = now.getHours() * 60 + now.getMinutes();
  return start < end ? local >= start && local < end : local >= start || local < end;
}

/**
 * Phase 18: a link that opens the conversation at a message (and, for a reply kept in its thread,
 * the thread).
 */
export function messageHref(conversationId: string, entry: Pick<ConversationEntryResponse, 'id' | 'threadRootId' | 'shownInConversation'>): string {
  const target = entry.threadRootId && !entry.shownInConversation ? `&thread=${encodeURIComponent(entry.threadRootId)}` : '';
  return `/conversations?id=${encodeURIComponent(conversationId)}&message=${encodeURIComponent(entry.id)}${target}`;
}
