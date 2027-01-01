import type { ConversationEntryResponse, ConversationSummaryResponse, CurrentUserResponse } from '@contracts';
import { unreadTotal } from '@shared/notificationRules';
import * as Notifications from 'expo-notifications';
import { ApiClient } from '../api/client';
import { messageBanner, placeOf, reminderBanner, supportBanner } from '../banners';
import { LocalStore } from '../localStore';
import { answerNotification, pushedMessage } from '../notificationActions';
import { Outbox } from '../outbox';

jest.mock('expo-file-system', () => ({}));
jest.mock('expo-secure-store', () => ({ getItem: () => null, setItem: () => undefined, getItemAsync: async () => null }));
jest.mock('expo-notifications', () => ({
  dismissNotificationAsync: jest.fn(() => Promise.resolve()),
  scheduleNotificationAsync: jest.fn(() => Promise.resolve('')),
}));

const nobody: ReadonlySet<string> = new Set();
const me = { id: 'me', preferences: { notificationPreviews: true } } as unknown as Pick<CurrentUserResponse, 'id' | 'preferences'>;
const withPreferences = (preferences: object) => ({ ...me, preferences: { ...me.preferences, ...preferences } }) as typeof me;
const chat = (id: string, extra: object = {}) => ({ id, type: 'direct', title: null, muted: false, unreadCount: 0, ...extra }) as unknown as ConversationSummaryResponse;
const event = (conversationId: string, body: string, extra: object = {}) => ({
  eventId: 'e',
  conversationId,
  entry: { id: 'm1', sequence: 7, body, actor: { id: 'ana', displayName: 'Ana' }, threadRootId: null, ...extra } as unknown as ConversationEntryResponse,
});

describe('banners while the app is open (Phase 138)', () => {
  const chats = [chat('d'), chat('g', { type: 'group', title: 'Team' }), chat('quiet', { type: 'group', title: 'Quiet', muted: true, notificationLevel: 'mentions' })];
  const banner = (e: ReturnType<typeof event> & { silent?: boolean }, place: ReturnType<typeof placeOf> = null, who = me, blocked = nobody) => messageBanner(e, chats, who, blocked, place);

  it('says who wrote, where and what', () => {
    expect(banner(event('d', '**Hi** there'))).toMatchObject({ id: 'd', title: 'Ana', body: 'Hi there', data: { conversationId: 'd', sequence: 7 } });
    expect(banner(event('g', 'Hi\nall'))).toMatchObject({ title: 'Team', body: 'Ana: Hi all' });
    expect(banner(event('g', ''))?.body).toBe('Ana sent a file');
    expect(banner(event('g', 'Secret'), null, withPreferences({ notificationPreviews: false }))?.body).toBe('New message from Ana');
  });

  it('stays away from the open chat or thread, your own messages, muted chats, blocked people and quiet hours', () => {
    expect(banner(event('d', 'Hi'), placeOf('/conversations/d'))).toBeNull();
    expect(banner(event('d', 'Hi'), placeOf('/conversations/g'))).not.toBeNull();
    expect(banner(event('d', 'Hi'), placeOf('/conversations/d/pins'))).not.toBeNull();
    const inThread = event('d', '@me', { threadRootId: 'r', mentions: { userIds: ['me'], everyone: false, here: false } });
    expect(banner(inThread, placeOf('/conversations/d'))?.data.threadRootId).toBe('r');
    expect(banner(inThread, placeOf('/conversations/d/thread/r'))).toBeNull();
    expect(banner(event('d', 'Hi', { actor: { id: 'me' } }))).toBeNull();
    expect(banner(event('quiet', 'Hi'))).toBeNull();
    // An assistant answers this website conversation (Phase 176).
    expect(banner({ ...event('d', 'Hi'), silent: true })).toBeNull();
    expect(banner(event('quiet', '@me', { mentions: { userIds: ['me'], everyone: false, here: false } }))).not.toBeNull();
    expect(banner(event('g', 'Hi'), null, me, new Set(['ana']))).toBeNull();
    expect(banner(event('d', 'Hi'), null, withPreferences({ quietHours: { enabled: true, start: '00:00', end: '23:59', timeZone: 'UTC' } }))).toBeNull();
  });

  it('announces reminders and support cases', () => {
    const due = { conversationId: 'd', messageId: 'm', threadRootId: null, authorName: 'Ana', excerpt: 'Call me' };
    expect(reminderBanner(due, me.preferences)).toMatchObject({ body: 'Ana: Call me', data: { url: '/conversations?id=d&message=m' } });
    const assigned = { conversationId: 's', organizationId: 'o', title: 'Help', routed: true };
    expect(supportBanner(assigned, me.preferences, null)).toMatchObject({ body: 'Help', data: { url: '/support?org=o&id=s' } });
    expect(supportBanner(assigned, withPreferences({ supportAssignmentAlerts: false }).preferences, null)).toBeNull();
    // Not over the case itself; managing it shows no messages.
    expect(supportBanner(assigned, me.preferences, placeOf('/support/s'))).toBeNull();
    expect(banner(event('s', 'Hi'), placeOf('/support/s'))).toBeNull();
    expect(placeOf('/support/s/manage')).toBeNull();
    expect(placeOf('/support')).toBeNull();
  });

  it('counts unread messages as the web app does', () => {
    expect(unreadTotal([chat('a', { unreadCount: 2 }), chat('b', { unreadCount: 3, muted: true }), chat('c', { unreadCount: 4, personallyArchived: true })])).toBe(2);
  });
});

describe('notification buttons (Phase 138)', () => {
  const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
  let date = 1000;
  const press = (actionIdentifier: string, data: object, userText?: string) =>
    ({ actionIdentifier, userText, notification: { date: ++date, request: { identifier: 'c1', content: { title: 'Ana', data } } } }) as unknown as Notifications.NotificationResponse;
  const session = (answer: () => Response | Promise<Response>) => {
    const calls: { path: string; body: Record<string, unknown> }[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      calls.push({ path: String(url).replace('https://x/api/v1/conversations/', ''), body: JSON.parse(String(init!.body)) });
      return answer();
    }) as unknown as typeof fetch);
    const store = new LocalStore({ read: () => null, write: () => undefined });
    return { calls, store, who: () => Promise.resolve({ api, store, outbox: new Outbox(store, api) }) };
  };
  const data = { conversationId: 'c1', sequence: '7', url: '/conversations?id=c1' };
  beforeEach(() => jest.clearAllMocks());

  it('reads the data of either platform', () => {
    expect(pushedMessage(data)).toEqual({ conversationId: 'c1', sequence: 7, threadRootId: null });
    expect(pushedMessage({ conversationId: 'c1', sequence: 7, threadRootId: 'r' })?.threadRootId).toBe('r');
    expect(pushedMessage({ url: '/contacts?tab=requests' })).toBeNull();
    expect(pushedMessage(null)).toBeNull();
  });

  it('sends the answer once, marks the chat as read and takes the notification away', async () => {
    const s = session(() => json(201, { id: 'm', sequence: 8 }));
    const response = press('reply', data, ' On my way ');
    await Promise.all([answerNotification(response, s.who), answerNotification(response, s.who)]);
    expect(s.calls.map((c) => c.path)).toEqual(['c1/messages', 'c1/read']);
    expect(s.calls[0]!.body).toMatchObject({ body: 'On my way', threadRootId: null, clientMessageId: `push-c1-${date}` });
    expect(s.calls[1]!.body).toEqual({ sequence: 7 });
    expect(Notifications.dismissNotificationAsync).toHaveBeenCalledWith('c1');
  });

  it('answers in the thread', async () => {
    const s = session(() => json(201, { id: 'm', sequence: 8 }));
    await answerNotification(press('reply', { ...data, threadRootId: 'r' }, 'Yes'), s.who);
    expect(s.calls[0]!.body).toMatchObject({ threadRootId: 'r' });
    expect(s.calls[1]!.path).toBe('c1/messages/r/thread/read');
  });

  it('answers when Android hands over the data as text, with the app closed', async () => {
    const s = session(() => json(201, { id: 'm', sequence: 8 }));
    const response = press('reply', data, 'Yes');
    const content = { ...response.notification.request.content, data: undefined, dataString: JSON.stringify(data) };
    const closed = { ...response, notification: { ...response.notification, request: { ...response.notification.request, content } } };
    await answerNotification(closed as unknown as Notifications.NotificationResponse, s.who);
    expect(s.calls.map((c) => c.path)).toEqual(['c1/messages', 'c1/read']);
  });

  it('keeps an answer that could not be sent, and says so', async () => {
    const s = session(() => Promise.reject(new TypeError('offline')));
    await answerNotification(press('reply', data, 'Yes'), s.who);
    expect(s.store.outbox('c1')).toMatchObject([{ body: 'Yes', failed: true }]);
    expect(Notifications.scheduleNotificationAsync).toHaveBeenCalledWith(expect.objectContaining({ identifier: 'c1', content: expect.objectContaining({ body: expect.stringContaining('not been sent yet') }) }));
    expect(Notifications.dismissNotificationAsync).not.toHaveBeenCalled();
  });

  it('marks as read without sending anything, and ignores taps', async () => {
    const s = session(() => json(200, {}));
    await answerNotification(press('read', data), s.who);
    await answerNotification(press('expo.modules.notifications.actions.DEFAULT', data), s.who);
    expect(s.calls.map((c) => c.path)).toEqual(['c1/read']);
    // For the person on its own server (Phase 128).
    const who = jest.fn(() => Promise.resolve(null));
    await answerNotification(press('reply', { ...data, address: 'https://b' }, 'Hi'), who);
    expect(who).toHaveBeenCalledWith('https://b');
    expect(Notifications.scheduleNotificationAsync).toHaveBeenCalledWith(expect.objectContaining({ content: expect.objectContaining({ body: expect.stringContaining('signed out') }) }));
  });
});
