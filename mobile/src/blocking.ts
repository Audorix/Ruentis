import type { ConversationEntryResponse, ConversationSummaryResponse, UserSummary } from '@contracts';

/** Phase 131: what is hidden because its author is somebody you blocked. */

export type BlockedIds = ReadonlySet<string>;
export type Author = Pick<UserSummary, 'id'> | null | undefined;
type Kind = ConversationSummaryResponse['type'] | undefined;

/** In groups and channels only: a direct chat with a blocked person stays readable, and website conversations are work. */
export const isHidden = (blocked: BlockedIds, type: Kind, author: Author) => (type === 'group' || type === 'channel') && !!author && blocked.has(author.id);

/** Whether a message can be reported and its author blocked: somebody else's, outside website conversations. */
export const canReport = (entry: Pick<ConversationEntryResponse, 'actor' | 'deletedAtUtc'>, type: Kind, meId: string | undefined) =>
  !!type && type !== 'website' && !!entry.actor && entry.actor.id !== meId && !entry.deletedAtUtc;

/** An event line ("pinned a message: …") without the words of a blocked person. */
export function withoutQuote(entry: ConversationEntryResponse, hide: (author: Author) => boolean, replacement: string): ConversationEntryResponse {
  return entry.replyTo && hide(entry.replyTo.author) ? { ...entry, replyTo: { ...entry.replyTo, excerpt: replacement } } : entry;
}
