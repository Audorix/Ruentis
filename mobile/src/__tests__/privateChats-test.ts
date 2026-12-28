import type { CurrentUserResponse, PrivateChatResponse, PrivateMessageResponse } from '@contracts';
import { HubConnectionState } from '@microsoft/signalr';
import { ApiClient } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { privateInviteBanner, privateMessageBanner } from '../banners';
import { invitationsIn, PendingMessage, privateChatAt, withMessages } from '../privateChats';
import { pushTarget } from '../push';
import { Realtime, type HubLike } from '../realtime/realtime';

jest.mock('expo-notifications', () => ({}));
jest.mock('expo-secure-store', () => ({}));

const me = { id: 'me', preferences: {} } as unknown as Pick<CurrentUserResponse, 'id' | 'preferences'>;
const message = (id: string, sequence: number, extra: object = {}) =>
  ({ id, sequence, authorId: 'ana', author: { id: 'ana', displayName: 'Ana' }, clientMessageId: `c-${id}`, body: 'Our secret', attachments: [], ...extra }) as unknown as PrivateMessageResponse;
const chat = (extra: object = {}) =>
  ({ id: 'p1', status: 'invited', isInitiator: false, counterpart: { id: 'ana', displayName: 'Ana' }, ...extra }) as unknown as PrivateChatResponse;
const allDay = { quietHours: { enabled: true, start: '00:00', end: '23:59', timeZone: 'UTC' } } as unknown as CurrentUserResponse['preferences'];

describe('temporary private chats (Phase 144)', () => {
  it('keeps each message once, in order', () => {
    const list = withMessages([message('b', 2)], [message('a', 1), message('b', 2)]);
    expect(list.map((m) => m.id)).toEqual(['a', 'b']);
  });

  it('does not send a message twice when the answer was lost', () => {
    let next = 0;
    const pending = new PendingMessage(() => `id${++next}`);
    expect(pending.idFor('Hi', ['f1'])).toBe('id1');
    expect(pending.idFor('Hi', ['f1'])).toBe('id1');
    expect(pending.arrived([message('x', 1, { clientMessageId: 'id1' })], 'me')).toBe(false); // somebody else's
    expect(pending.arrived([message('x', 1, { authorId: 'me', clientMessageId: 'id1' })], 'me')).toBe(true);
    expect(pending.idFor('Hi', ['f1'])).toBe('id2'); // the same words again are a new message
    expect(pending.idFor('Hi!', ['f1'])).toBe('id3');
  });

  it('tells invitations from chats you started', () => {
    expect(invitationsIn([chat(), chat({ isInitiator: true }), chat({ status: 'active' })])).toHaveLength(1);
  });

  it('opens from a notification and knows which one is on the screen', () => {
    expect(pushTarget('/private?id=p1')).toEqual({ pathname: '/private/[id]', params: { id: 'p1' } });
    expect(privateChatAt('/private/p1')).toBe('p1');
    expect([privateChatAt('/private'), privateChatAt('/private/new'), privateChatAt('/conversations/p1')]).toEqual([null, null, null]);
  });

  it('announces invitations and messages without what was written', () => {
    expect(privateInviteBanner(chat(), me.preferences, null)?.body).toContain('Ana');
    expect(privateInviteBanner(chat({ isInitiator: true }), me.preferences, null)).toBeNull();
    expect(privateInviteBanner(chat({ status: 'active' }), me.preferences, null)).toBeNull();
    expect(privateInviteBanner(undefined, me.preferences, null)).toBeNull();
    const event = { chatId: 'p1', message: message('a', 1) };
    const banner = privateMessageBanner(event, me, null);
    expect(banner).toMatchObject({ id: 'private-p1', title: 'Private message from Ana', data: { url: '/private?id=p1' } });
    expect(JSON.stringify(banner)).not.toContain('Our secret');
    expect(privateMessageBanner(event, me, 'p1')).toBeNull();
    expect(privateMessageBanner(event, me, 'p2')).not.toBeNull();
    expect(privateMessageBanner({ chatId: 'p1', message: message('a', 1, { authorId: 'me' }) }, me, null)).toBeNull();
    const noon = new Date('2026-12-28T12:00:00Z');
    expect(privateMessageBanner(event, { ...me, preferences: allDay }, null, noon)).toBeNull();
    expect(privateInviteBanner(chat(), allDay, null, noon)).toBeNull();
  });

  it('hears of private chats and their messages', async () => {
    const handlers = new Map<string, (event: unknown) => void>();
    const nothing = () => undefined;
    const hub = { state: HubConnectionState.Connected, start: async () => undefined, stop: async () => undefined, invoke: async () => undefined, on: (name: string, h: (event: unknown) => void) => void handlers.set(name, h), onreconnecting: nothing, onreconnected: nothing, onclose: nothing };
    const realtime = new Realtime('https://chat.example.com', () => hub as unknown as HubLike);
    const heard: string[] = [];
    const off = realtime.onPrivateChat((e) => heard.push(`${e.chatId} ${e.status}`));
    realtime.onPrivateMessage((e) => heard.push(`${e.chatId} ${e.message.id}`));
    await realtime.start();
    handlers.get('PrivateChatChanged')!({ chatId: 'p1', status: 'active', reason: null });
    handlers.get('PrivateMessageCreated')!({ chatId: 'p1', message: message('a', 1) });
    off();
    handlers.get('PrivateChatChanged')!({ chatId: 'p1', status: 'ended', reason: 'ended' });
    expect(heard).toEqual(['p1 active', 'p1 a']);
  });

  it('calls the server', async () => {
    const calls: string[] = [];
    const caching = new Set<string | null>();
    const api = new ApiClient('https://chat.example.com', (async (url: string, init: RequestInit) => {
      calls.push(`${init.method ?? 'GET'} ${String(url).replace('https://chat.example.com', '')} ${typeof init.body === 'string' ? init.body : ''}`.trim());
      caching.add(new Headers(init.headers).get('Cache-Control'));
      return new Response(JSON.stringify({ id: 'p1' }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    }) as unknown as typeof fetch);
    await knockTwice.startPrivateChat(api, 'ana', 'o1');
    await knockTwice.acceptPrivateChat(api, 'p1');
    await knockTwice.sendPrivateMessage(api, 'p1', { clientMessageId: 'c', body: 'Hi', attachmentIds: [] });
    await knockTwice.endPrivateChat(api, 'p1');
    expect(calls.filter((c) => c.includes('private-chats'))).toEqual([
      'POST /api/v1/private-chats {"userId":"ana","organizationId":"o1"}',
      'POST /api/v1/private-chats/p1/accept',
      'POST /api/v1/private-chats/p1/messages {"clientMessageId":"c","body":"Hi","attachmentIds":[]}',
      'DELETE /api/v1/private-chats/p1',
    ]);
    expect([...caching]).toEqual(['no-store']); // the phone's cache keeps none of it
    expect(knockTwice.privateContentPath('p1', 'f 1')).toBe('/api/v1/private-chats/p1/attachments/f%201/content');
  });
});
