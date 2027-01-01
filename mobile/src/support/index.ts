import type { ConversationEntryResponse, OrganizationMembersResponse, OrganizationResponse, SupportNoteResponse, SupportStatus, UserSummary } from '@contracts';
import { inMainTimeline } from '../timeline';

/** The support desk on the phone (Phase 141), with the web's rules. */

/** Organizations whose support inbox the person works: support agents, owners and administrators. */
export const supportOrganizations = (organizations: readonly OrganizationResponse[]) =>
  organizations.filter((o) => o.supportAgent || o.myPermissions.includes('organization.manage'));

export type SupportQueue = 'mine' | 'waiting' | 'pending' | 'closed';
export const supportQueues: readonly SupportQueue[] = ['mine', 'waiting', 'pending', 'closed'];

export interface InboxFilter {
  status: SupportStatus | 'all';
  mine?: boolean;
  assignment?: 'assigned' | 'unassigned';
  q?: string;
  sort?: 'oldest' | 'newest';
  take: number;
}

/** Open cases with the longest quiet first; resolved ones with the newest first. */
export function queueFilter(queue: SupportQueue, q: string, take: number): InboxFilter {
  const base = { q: q.trim(), take };
  switch (queue) {
    case 'mine':
      return { ...base, status: 'open', mine: true, assignment: 'assigned', sort: 'oldest' };
    case 'waiting':
      return { ...base, status: 'open', assignment: 'unassigned', sort: 'oldest' };
    case 'pending':
      return { ...base, status: 'pending', sort: 'oldest' };
    case 'closed':
      return { ...base, status: 'closed', sort: 'newest' };
  }
}

export function inboxQuery(filter: InboxFilter): string {
  const params = [`status=${filter.status}`, `take=${filter.take}`, `sort=${filter.sort ?? 'newest'}`];
  if (filter.mine) params.push('mine=true');
  if (filter.assignment) params.push(`assignment=${filter.assignment}`);
  if (filter.q) params.push(`q=${encodeURIComponent(filter.q)}`);
  return params.join('&');
}

export type CaseLine = { id: string; at: string } & ({ kind: 'entry'; entry: ConversationEntryResponse } | { kind: 'note'; note: SupportNoteResponse });

const shownEvents: readonly string[] = ['assigned', 'status_changed', 'member_added'];

/**
 * Messages, what happened to the case and the team's notes, newest first. Notes from before the
 * loaded messages wait until those are loaded (`more`), so they do not pile up above them.
 */
export function caseLines(entries: readonly ConversationEntryResponse[], notes: readonly SupportNoteResponse[], more: boolean): CaseLine[] {
  const from = more ? (entries[0]?.createdAtUtc ?? '') : '';
  return [
    ...entries
      .filter((e) => (e.kind === 'message' ? inMainTimeline(e) : shownEvents.includes(e.kind)))
      .map((entry): CaseLine => ({ kind: 'entry', id: entry.id, at: entry.createdAtUtc, entry })),
    ...notes.filter((n) => !from || Date.parse(n.createdAtUtc) >= Date.parse(from)).map((note): CaseLine => ({ kind: 'note', id: note.id, at: note.createdAtUtc, note })),
  ]
    .map((line, index) => ({ line, index }))
    .sort((a, b) => Date.parse(b.line.at) - Date.parse(a.line.at) || b.index - a.index)
    .map(({ line }) => line);
}

/** Fills the placeholders of a saved reply: {{customer}} (the first name), {{agent}} and {{case}}. */
export function fillSavedReply(body: string, values: { customer: string; agent: string; caseNumber?: number | null }): string {
  const filled: Record<string, string> = {
    customer: values.customer.split(' ')[0] ?? values.customer,
    agent: values.agent,
    case: values.caseNumber ? `#${values.caseNumber}` : '',
  };
  return body.replace(/\{\{\s*(customer|agent|case)\s*\}\}/gi, (_, name: string) => filled[name.toLowerCase()]!);
}

/** Text put behind what is already written. */
export const appended = (draft: string, text: string) => (!draft.trim() ? text : /\s$/.test(draft) ? draft + text : `${draft} ${text}`);

/** A whole text, such as a draft by AI, goes below what is written (Phase 97). */
export const below = (written: string, text: string) => (written.trim() ? `${written.trimEnd()}\n\n${text}` : text);

/** Who can be given a case: support agents, owners and administrators, and whoever has it now. */
export function possibleAssignees(members: OrganizationMembersResponse['members'], current: UserSummary | null, me: string | undefined): UserSummary[] {
  const people = members.filter((m) => m.supportAgent || m.role === 'owner' || m.role === 'administrator').map((m) => m.user);
  if (current && !people.some((p) => p.id === current.id)) people.push(current);
  return people.sort((a, b) => Number(b.id === me) - Number(a.id === me) || a.displayName.localeCompare(b.displayName));
}

/**
 * Who had the case when this change was decided: the server refuses it if that is no longer true.
 * The note is for the team only.
 */
export function assignment(assigneeId: string | null, expected: string | null, note = '') {
  return {
    assigneeId,
    ...(expected ? { expectedAssigneeId: expected } : { expectUnassigned: true }),
    ...(note.trim() ? { note: note.trim() } : {}),
  };
}

/** A tag as the server keeps it; null for nothing new. */
export function newTag(text: string, tags: readonly string[]): string | null {
  const tag = text.trim().replace(/\s+/g, ' ').toLowerCase();
  return tag && !tags.includes(tag) ? tag : null;
}

/** The customer as a face: a visitor has no photo. */
export const customerFace = (id: string, name: string): Pick<UserSummary, 'id' | 'avatar'> => ({
  id,
  avatar: { initials: name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('') },
});
