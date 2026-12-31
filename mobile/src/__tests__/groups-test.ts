import type { ChannelDetailResponse, ChannelResponse, ConversationDetailResponse } from '@contracts';
import { candidates, channelLists, memberActions, placeOf, startPlace, type Member } from '../groups';
import { confirmText, countText, organizationInvitationText, roleText } from '../i18n';

const person = (id: string, displayName = id, deleted = false) => ({ id, displayName, avatar: { initials: 'X' }, deleted }) as never as Member['user'];
const member = (id: string, role: Member['role'], host = false): Member => ({ user: person(id), role, host });
const detail = (type: string, myRole: string, participants: [string, string][] = []) =>
  ({ conversation: { id: 'c', type, myRole }, description: null, participants: participants.map(([id, role]) => ({ user: person(id), role })) }) as never as ConversationDetailResponse;
const channel = (over: Partial<ChannelResponse>): ChannelResponse =>
  ({ id: 'x', name: 'x', description: null, visibility: 'public', joined: false, archivedAtUtc: null, lastActivityAtUtc: '2026-12-01T00:00:00Z', ...over }) as ChannelResponse;

describe('placeOf', () => {
  it('lets owners and administrators manage a group', () => {
    expect(placeOf(detail('group', 'administrator', [['a', 'owner']]), null)).toMatchObject({ kind: 'group', canManage: true, members: [{ role: 'owner', host: false }] });
    expect(placeOf(detail('group', 'member'), null).canManage).toBe(false);
    expect(placeOf(detail('direct', 'owner'), null)).toMatchObject({ kind: 'other', canManage: false });
  });

  it("takes a channel's managers and host from the channel, and changes nothing without it", () => {
    const answer = { channel: { myRole: 'manager', canManage: true, hostUserId: 'b' }, members: [{ user: person('b'), role: 'manager' }, { user: person('g'), role: 'guest' }] } as never as ChannelDetailResponse;
    expect(placeOf(detail('channel', 'administrator'), answer)).toMatchObject({ kind: 'channel', myRole: 'manager', canManage: true, members: [{ host: true }, { role: 'guest', host: false }] });
    expect(placeOf(detail('channel', 'administrator', [['a', 'administrator']]), null)).toMatchObject({ myRole: 'manager', canManage: false, members: [{ role: 'manager' }] });
  });
});

describe('memberActions', () => {
  const group = (myRole: Member['role']) => ({ kind: 'group' as const, myRole, canManage: myRole !== 'member' });
  it('follows the group rules of the server', () => {
    expect(memberActions(group('owner'), member('b', 'administrator'), 'me')).toEqual({ roles: ['owner', 'member'], remove: true });
    expect(memberActions(group('owner'), member('me', 'owner'), 'me')).toEqual({ roles: [], remove: false });
    expect(memberActions(group('administrator'), member('b', 'member'), 'me')).toEqual({ roles: [], remove: true });
    expect(memberActions(group('administrator'), member('b', 'administrator'), 'me')).toEqual({ roles: [], remove: false });
    expect(memberActions(group('member'), member('b', 'member'), 'me')).toEqual({ roles: [], remove: false });
    // Phase 170: a bot never gets a role.
    const bot = member('b', 'member');
    bot.user.bot = true;
    expect(memberActions(group('owner'), bot, 'me')).toEqual({ roles: [], remove: true });
    expect(memberActions(group('member'), bot, 'me')).toEqual({ roles: [], remove: false });
  });

  it('offers managers of a channel to make others managers, but not guests or the host', () => {
    const place = { kind: 'channel' as const, myRole: 'manager' as const, canManage: true };
    expect(memberActions(place, member('b', 'member'), 'me').roles).toEqual(['manager']);
    expect(memberActions(place, member('b', 'manager'), 'me').roles).toEqual(['member']);
    expect(memberActions(place, member('b', 'manager', true), 'me').roles).toEqual([]);
    expect(memberActions(place, member('g', 'guest'), 'me')).toEqual({ roles: [], remove: true });
  });
});

it('offers people by name once each, without those inside and deleted accounts', () => {
  const people = [person('1', 'Zoë'), person('2', 'José'), person('2', 'José'), person('3', 'Ana'), person('4', 'Gone', true)];
  expect(candidates(people, new Set(['3']), '').map((p) => p.displayName)).toEqual(['José', 'Zoë']);
  expect(candidates(people, new Set(), 'jose').map((p) => p.id)).toEqual(['2']);
});

it('lists channels by what you can do, most recent first, and finds them by name or description', () => {
  const channels = [
    channel({ id: 'old', joined: true }),
    channel({ id: 'new', joined: true, lastActivityAtUtc: '2026-12-05T00:00:00Z' }),
    channel({ id: 'open', name: 'Diseño', description: 'Colours' }),
    channel({ id: 'gone', joined: true, archivedAtUtc: '2026-12-02T00:00:00Z' }),
  ];
  const all = channelLists(channels, '');
  expect([all.joined.map((c) => c.id), all.discover.map((c) => c.id), all.archived.map((c) => c.id)]).toEqual([['new', 'old'], ['open'], ['gone']]);
  expect(channelLists(channels, 'diseno').discover).toHaveLength(1);
  expect(channelLists(channels, 'colour')).toMatchObject({ joined: [], discover: [{ id: 'open' }] });
});

it('starts where the most recently active channel is', () => {
  const at = (organizationId: string, day: string, type = 'channel') => ({ type, organizationId, workspaceId: `w-${organizationId}`, lastActivityAtUtc: `2026-12-${day}T00:00:00Z` }) as never;
  const organizations = [{ id: 'a' }, { id: 'b' }];
  expect(startPlace([at('a', '01'), at('b', '03'), at('guest', '09'), at('a', '08', 'group')], organizations)).toEqual({ organizationId: 'b', workspaceId: 'w-b' });
  expect(startPlace([], organizations)).toEqual({ organizationId: 'a', workspaceId: null });
  expect(startPlace([], [])).toBeNull();
});

it("uses the web app's texts", () => {
  expect(countText('participants', 1, 'en')).toBe('1 participant');
  expect(countText('members', 3, 'es')).toBe('3 miembros');
  expect(countText('invitations', 2, 'en')).toBe('2 invitations');
  expect(confirmText('leaveChannel', '#news', 'en')).toEqual({ title: 'Leave #news?', text: 'You lose access to its history.', action: 'Leave channel' });
  expect(organizationInvitationText(undefined, 'Acme', 'en')).toBe('Someone invites you to join Acme');
  expect(organizationInvitationText('Ana', 'Acme', 'es')).toBe('Ana le invita a unirse a Acme');
  expect(roleText('manager', 'en')).toBe('Manager');
  expect(roleText('owner', 'en')).toBe('Owner');
});
