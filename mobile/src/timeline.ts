import type { ConversationEntryResponse, ConversationHistoryResponse } from '@contracts';

/**
 * Adds or replaces an entry (by id, keeping the highest version: realtime events arrive at least
 * once and may overtake each other) and keeps the timeline in sequence order.
 */
export function upsertEntry(entries: readonly ConversationEntryResponse[], entry: ConversationEntryResponse): ConversationEntryResponse[] {
  const index = entries.findIndex((e) => e.id === entry.id);
  if (index >= 0) {
    if ((entries[index]!.version ?? 0) > (entry.version ?? 0)) return [...entries];
    const next = [...entries];
    // Whether you saved it is only yours, so live events leave it out: keep what is known.
    const saved = entries[index]!.saved;
    next[index] = saved && entry.saved == null ? { ...entry, saved } : entry;
    return next;
  }
  return [...entries, entry].sort((a, b) => a.sequence - b.sequence);
}

/**
 * Puts the newest page into what the screen shows. `kept` are the entries from the phone's copy: the
 * server's page replaces them, because they may have been changed or deleted since. After a long
 * time offline the page may not reach what was shown: then it starts again from the page
 * (`restart`), rather than leaving a gap nobody sees.
 */
export function mergeHistory(
  current: readonly ConversationEntryResponse[],
  page: Pick<ConversationHistoryResponse, 'items' | 'hasMore'>,
  kept: ReadonlySet<string> | null,
): { entries: ConversationEntryResponse[]; restart: boolean } {
  const first = page.items[0]?.sequence ?? 0;
  const last = page.items.at(-1)?.sequence ?? 0;
  const ids = new Set(page.items.map((e) => e.id));
  const restart = !!kept || (page.hasMore && !current.some((e) => ids.has(e.id)));
  // Newer ones arrived live while the page was on its way.
  const stay = current.filter((e) => !kept?.has(e.id) && (e.sequence > last || (!restart && e.sequence < first)));
  return { entries: page.items.reduce(upsertEntry, stay), restart };
}

/** Main-timeline messages and events; thread replies stay in their thread (shown on the web). */
export const inMainTimeline = (entry: ConversationEntryResponse) => !entry.threadRootId || entry.shownInConversation === true;

/** A random client message id (RFC 4122 version 4 layout). */
export function newClientMessageId(random: () => number = Math.random): string {
  const hex = (n: number) => Array.from({ length: n }, () => Math.floor(random() * 16).toString(16)).join('');
  return `${hex(8)}-${hex(4)}-4${hex(3)}-${((Math.floor(random() * 4) + 8).toString(16))}${hex(3)}-${hex(12)}`;
}

/**
 * Adds a live entry. A thread reply that was not known yet also counts on its first message, so
 * "1 reply" appears without reloading.
 */
export function receiveEntry(entries: readonly ConversationEntryResponse[], entry: ConversationEntryResponse): ConversationEntryResponse[] {
  const isNewReply = !!entry.threadRootId && !entries.some((e) => e.id === entry.id);
  const next = upsertEntry(entries, entry);
  if (!isNewReply) return next;
  return next.map((e) =>
    e.id === entry.threadRootId
      ? {
          ...e,
          thread: {
            replyCount: (e.thread?.replyCount ?? 0) + 1,
            lastReplyAtUtc: entry.createdAtUtc,
            following: e.thread?.following ?? null,
            unread: e.thread?.unread ?? null,
          },
        }
      : e,
  );
}
