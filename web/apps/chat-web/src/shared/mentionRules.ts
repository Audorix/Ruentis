import type { ConversationDetailResponse, ConversationEntryResponse, UserSummary } from './api/contracts';
import type { RichTextMentions } from './messageFormat';

/** Phase 17: the rules for @mentions (ADR-031), shared by the web and mobile apps. */

/** Matches the server default (Messaging:EveryoneMentionLimit); the server enforces the real value. */
export const everyoneMentionLimit = 20;

export interface MentionCandidate {
  /** User id; "everyone" / "here" for the broadcasts. */
  id: string;
  label: string;
  kind: 'user' | 'everyone' | 'here';
  user?: UserSummary;
}

export const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** People one may mention in the conversation, plus @everyone / @here where allowed. */
export function mentionCandidates(detail: ConversationDetailResponse | null, me: string): MentionCandidate[] {
  if (!detail || detail.conversation.type === 'website') return [];
  const c = detail.conversation;
  const people: MentionCandidate[] = detail.participants
    .filter((p) => p.user.id !== me && !p.user.deleted)
    .map((p) => ({ id: p.user.id, label: p.user.displayName, kind: 'user', user: p.user }));
  const room = c.type === 'group' || c.type === 'channel';
  const manager = c.myRole === 'owner' || c.myRole === 'administrator';
  const broadcasts: MentionCandidate[] =
    room && (detail.participants.length <= everyoneMentionLimit || manager)
      ? [
          { id: 'everyone', label: 'everyone', kind: 'everyone' },
          { id: 'here', label: 'here', kind: 'here' },
        ]
      : [];
  return [...broadcasts, ...people];
}

export interface MentionQuery {
  text: string;
  start: number;
  caret: number;
}

/** The name being typed after "@" at the caret, or null. */
export function mentionQuery(text: string, caret: number): MentionQuery | null {
  const match = /(^|[\s([{"'])@([^\s@]{0,40})$/u.exec(text.slice(0, caret));
  return match ? { text: match[2]!, start: caret - match[2]!.length - 1, caret } : null;
}

/** Whom to suggest for it: names that start with it first. */
export function matchingCandidates(candidates: readonly MentionCandidate[], query: MentionQuery): MentionCandidate[] {
  const q = fold(query.text);
  return candidates.filter((c) => fold(c.label).includes(q)).sort((a, b) => Number(!fold(a.label).startsWith(q)) - Number(!fold(b.label).startsWith(q))).slice(0, 8);
}

/** The text with the candidate's name in place of what was typed, and the caret behind it. */
export function insertMention(text: string, query: MentionQuery, candidate: MentionCandidate): { text: string; caret: number } {
  const insert = `@${candidate.label} `;
  const rest = text.slice(query.caret);
  return { text: text.slice(0, query.start) + insert + (rest.startsWith(' ') ? rest.slice(1) : rest), caret: query.start + insert.length };
}

/** Who to highlight in a message: the people it mentions (by their current names), and you. */
export function mentionsOf(entry: ConversationEntryResponse, names: Map<string, string>, me: string): RichTextMentions | undefined {
  const m = entry.mentions;
  if (!m) return undefined;
  return {
    names: m.userIds.map((id) => names.get(id)).filter((n): n is string => Boolean(n)),
    everyone: m.everyone,
    here: m.here,
    ...(names.get(me) ? { self: names.get(me)! } : {}),
  };
}
