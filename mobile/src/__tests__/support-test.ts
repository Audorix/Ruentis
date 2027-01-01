import type { ConversationEntryResponse, OrganizationResponse, SupportNoteResponse, UserSummary } from '@contracts';
import { ApiClient } from '../api/client';
import { ruentis } from '../api/ruentis';
import { agoText, dueText } from '../i18n';
import { appended, assignment, below, caseLines, fillSavedReply, inboxQuery, newTag, possibleAssignees, queueFilter, supportOrganizations } from '../support';

jest.mock('expo-file-system', () => ({}));

const at = (minute: number) => `2026-01-05T10:${String(minute).padStart(2, '0')}:00Z`;
const entry = (id: string, minute: number, extra: object = {}) =>
  ({ id, sequence: minute, kind: 'message', threadRootId: null, createdAtUtc: at(minute), ...extra }) as unknown as ConversationEntryResponse;
const note = (id: string, minute: number) => ({ id, body: id, createdAtUtc: at(minute) }) as unknown as SupportNoteResponse;
const person = (id: string, displayName: string) => ({ id, displayName }) as unknown as UserSummary;

describe('the support inbox (Phase 141)', () => {
  it('is for support agents, owners and administrators', () => {
    const organization = (id: string, supportAgent: boolean, myPermissions: string[]) => ({ id, supportAgent, myPermissions }) as unknown as OrganizationResponse;
    const list = [organization('agent', true, []), organization('manager', false, ['organization.manage']), organization('member', false, ['channels.create'])];
    expect(supportOrganizations(list).map((o) => o.id)).toEqual(['agent', 'manager']);
  });

  it('asks for your open cases, the waiting ones, and the oldest first', () => {
    expect(inboxQuery(queueFilter('mine', '', 20))).toBe('status=open&take=20&sort=oldest&mine=true&assignment=assigned');
    expect(inboxQuery(queueFilter('waiting', ' späť & co ', 20))).toBe(`status=open&take=20&sort=oldest&assignment=unassigned&q=${encodeURIComponent('späť & co')}`);
    expect(inboxQuery(queueFilter('pending', '', 40))).toBe('status=pending&take=40&sort=oldest');
    expect(inboxQuery(queueFilter('closed', '', 20))).toBe('status=closed&take=20&sort=newest');
  });

  it('says how long ago something was and when a reply is due', () => {
    const now = Date.parse('2026-01-05T12:00:00Z');
    expect(agoText('2026-01-05T11:59:50Z', now, 'en')).toBe('now');
    expect(agoText('2026-01-05T11:48:00Z', now, 'en')).toBe('12 min');
    expect(agoText('2026-01-05T11:00:00Z', now, 'en')).toBe('1 hour');
    expect(agoText('2026-01-03T12:00:00Z', now, 'en')).toBe('2 days');
    expect(dueText('2026-01-05T12:12:00Z', now, 'en')).toEqual({ text: 'Reply due in 12 min', overdue: false });
    expect(dueText('2026-01-05T10:30:00Z', now, 'en')).toEqual({ text: 'Reply overdue by 1 h 30 min', overdue: true });
    expect(dueText('2026-01-05T09:00:00Z', now, 'es').overdue).toBe(true);
  });
});

describe('a support case (Phase 141)', () => {
  it('puts messages, events and notes in one order, newest first', () => {
    const entries = [
      entry('hello', 1),
      entry('taken', 2, { kind: 'assigned' }),
      entry('pinned', 3, { kind: 'pinned' }),
      entry('in-thread', 4, { threadRootId: 'hello' }),
      entry('answer', 6),
    ];
    expect(caseLines(entries, [note('n5', 5), note('n7', 7)], false).map((l) => l.id)).toEqual(['n7', 'answer', 'n5', 'taken', 'hello']);
  });

  it('keeps notes older than the loaded messages back until those are loaded', () => {
    const entries = [entry('later', 10)];
    expect(caseLines(entries, [note('old', 1), note('new', 11)], true).map((l) => l.id)).toEqual(['new', 'later']);
    expect(caseLines(entries, [note('old', 1), note('new', 11)], false).map((l) => l.id)).toEqual(['new', 'later', 'old']);
    expect(caseLines([], [note('old', 1)], false).map((l) => l.id)).toEqual(['old']);
  });

  it('fills a saved reply and puts it behind what is written', () => {
    const values = { customer: 'Vera Vidal', agent: 'Ana', caseNumber: 12 };
    expect(fillSavedReply('Hi {{customer}}, {{ Agent }} here about {{case}}. {{other}}', values)).toBe('Hi Vera, Ana here about #12. {{other}}');
    expect(fillSavedReply('Case {{case}}', { ...values, caseNumber: null })).toBe('Case ');
    expect(appended('', 'Hello')).toBe('Hello');
    expect(appended('Good morning.', 'Hello')).toBe('Good morning. Hello');
    expect(appended('Good morning.\n', 'Hello')).toBe('Good morning.\nHello');
    expect(below(' ', 'Hello')).toBe('Hello');
    expect(below('Good morning. ', 'Hello')).toBe('Good morning.\n\nHello');
  });

  it('offers agents and managers, you first, and whoever has the case', () => {
    const member = (user: UserSummary, role: string, supportAgent = false) => ({ user, role, supportAgent });
    const members = [
      member(person('z', 'Zoe'), 'member', true),
      member(person('me', 'Mia'), 'member', true),
      member(person('o', 'Olga'), 'owner'),
      member(person('m', 'Max'), 'member'),
    ] as unknown as Parameters<typeof possibleAssignees>[0];
    expect(possibleAssignees(members, null, 'me').map((p) => p.id)).toEqual(['me', 'o', 'z']);
    expect(possibleAssignees(members, person('gone', 'Gus'), 'me').map((p) => p.id)).toEqual(['me', 'gone', 'o', 'z']);
  });

  it('says who had the case when it was given to someone', () => {
    expect(assignment('b', 'a', ' Refund agreed ')).toEqual({ assigneeId: 'b', expectedAssigneeId: 'a', note: 'Refund agreed' });
    expect(assignment('b', null)).toEqual({ assigneeId: 'b', expectUnassigned: true });
    expect(assignment(null, 'a')).toEqual({ assigneeId: null, expectedAssigneeId: 'a' });
  });

  it('writes tags as the server keeps them', () => {
    expect(newTag('  Late   Delivery ', [])).toBe('late delivery');
    expect(newTag('VIP', ['vip'])).toBeNull();
    expect(newTag('  ', [])).toBeNull();
  });

  it('sends each change to its own address', async () => {
    const calls: string[] = [];
    const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'content-type': 'application/json' } });
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json({ token: 't', headerName: 'X-CSRF-TOKEN' });
      calls.push(`${init?.method ?? 'GET'} ${String(url).replace('https://x/api/v1/', '')} ${init?.body ? String(init.body) : ''}`.trim());
      return json({});
    }) as typeof fetch);
    await ruentis.changeCase(api, 'c', { status: 'closed' });
    await ruentis.changeCase(api, 'c', { subject: null });
    await ruentis.changeCase(api, 'c', { tags: ['a'] });
    await ruentis.claimCase(api, 'c');
    await ruentis.setAvailability(api, 'o', 'away');
    expect(calls).toEqual([
      'PUT support/conversations/c/status {"status":"closed"}',
      'PUT support/conversations/c/subject {"subject":null}',
      'PUT support/conversations/c/tags {"tags":["a"]}',
      'POST support/conversations/c/claim',
      'PUT organizations/o/support/me/availability {"availability":"away"}',
    ]);
  });
});
