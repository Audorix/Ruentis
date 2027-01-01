import type { ConversationSummaryResponse, CurrentUserResponse } from '@contracts';
import * as Notifications from 'expo-notifications';
import { AppState } from 'react-native';
import { accountOn, acting, unsentOn } from '../accounts';
import { Realtime, type HubLike } from '../realtime/realtime';
import { servers } from '../servers';
import { removeServer, signOutOf } from '../signingOut';
import { unreadCounts } from '../unread';
import { watchServer } from '../watchServer';

const mockFiles = new Map<string, string>();
const mockSecure = new Map<string, string>();
jest.mock('expo-file-system', () => {
  class File {
    path: string;
    constructor(...parts: (string | { path: string })[]) {
      this.path = parts.map((p) => (typeof p === 'string' ? p : p.path)).join('/');
    }
    get exists() {
      return [...mockFiles.keys()].some((name) => name === this.path || name.startsWith(`${this.path}/`));
    }
    textSync() {
      return mockFiles.get(this.path)!;
    }
    create() {}
    writeSync(text: string) {
      mockFiles.set(this.path, text);
    }
    delete() {
      for (const name of [...mockFiles.keys()]) if (name === this.path || name.startsWith(`${this.path}/`)) mockFiles.delete(name);
    }
  }
  return { File, Directory: File, Paths: { document: 'doc', cache: 'cache' } };
});
jest.mock('expo-secure-store', () => ({
  getItem: (name: string) => mockSecure.get(name) ?? null,
  setItem: (name: string, value: string) => void mockSecure.set(name, value),
  getItemAsync: async (name: string) => mockSecure.get(name) ?? null,
  setItemAsync: async (name: string, value: string) => void mockSecure.set(name, value),
  deleteItemAsync: async (name: string) => void mockSecure.delete(name),
}));
jest.mock('expo-crypto', () => ({
  CryptoDigestAlgorithm: {},
  getRandomBytesAsync: async (n: number) => Uint8Array.from({ length: n }, () => Math.floor(Math.random() * 256)),
  digestStringAsync: async (_: string, text: string) => text,
}));
jest.mock('expo-document-picker', () => ({}));
jest.mock('expo-image-picker', () => ({}));
jest.mock('expo-sharing', () => ({}));
jest.mock('expo-notifications', () => ({
  getPermissionsAsync: async () => ({ granted: true }),
  getDevicePushTokenAsync: async () => ({ data: 'token-of-this-phone' }),
  addPushTokenListener: () => ({ remove: () => undefined }),
  scheduleNotificationAsync: jest.fn(async () => ''),
  getPresentedNotificationsAsync: jest.fn(async () => []),
  dismissNotificationAsync: jest.fn(async () => undefined),
}));

const a = 'https://a.example.org';
const b = 'https://b.example.org';
const person = (id: string) => ({ id, email: `${id}@example.org`, displayName: id, preferences: {}, permissions: [] }) as unknown as CurrentUserResponse;
const chat = (id: string, more: object = {}) => ({ id, type: 'direct', title: null, unreadCount: 0, lastSequence: 1, lastReadSequence: 1, ...more }) as unknown as ConversationSummaryResponse;
const settle = () => new Promise((resolve) => setTimeout(resolve, 400));

/** What the two servers answer; every call is kept. */
let calls: string[] = [];
let refuse: string | null = null;
let offline: string | null = null;
let chats: ConversationSummaryResponse[] = [];
globalThis.fetch = (async (input: RequestInfo | URL, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? 'GET';
  calls.push(`${method} ${url}`);
  if (offline && url.startsWith(offline)) throw new TypeError('offline');
  const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
  if (refuse && url.startsWith(refuse)) return json(401, { code: 'unauthenticated' });
  if (url.endsWith('/csrf')) return json(200, { token: 't', headerName: 'X' });
  if (url.endsWith('/users/me')) return json(200, person(url.startsWith(a) ? 'ana' : 'ben'));
  if (url.endsWith('/notifications/devices') && method === 'GET') return json(200, { platforms: ['ios', 'android'], gatewayServer: url.startsWith(a) ? 's1' : 's2' });
  if (url.endsWith('/conversations')) return json(200, chats);
  if (url.endsWith('/messages')) return json(201, { id: 'm', sequence: 2 });
  return json(200, []);
}) as typeof fetch;

function connection(server: string) {
  const on = new Map<string, (event: unknown) => void>();
  const hub = {
    start: async () => undefined,
    stop: async () => undefined,
    on: (name: string, listener: (event: unknown) => void) => void on.set(name, listener),
    invoke: async () => [],
    onreconnecting: () => undefined,
    onreconnected: () => undefined,
    onclose: () => undefined,
    state: 'Connected',
  } as unknown as HubLike;
  return { realtime: new Realtime(server, () => hub), tell: (name: string, event: unknown) => on.get(name)!(event) };
}

const shown = jest.mocked(Notifications.scheduleNotificationAsync);
AppState.currentState = 'active';
let stop: (() => void) | null = null;
beforeEach(() => {
  calls = [];
  refuse = null;
  offline = null;
  chats = [chat('c1', { unreadCount: 3, lastSequence: 4 })];
  shown.mockClear();
  for (const [server, id] of [[b, 'ben'], [a, 'ana']] as const) {
    servers.open(server);
    servers.signedIn(server, person(id));
    accountOn(server).copy.confirm(server, person(id));
  }
});
afterEach(() => {
  stop?.();
  stop = null;
});

describe('a server that is not on the screen (Phase 128)', () => {
  it('counts its unread messages, sends what waits there and registers this phone', async () => {
    unsentOn(b, 'ben').store.queue('c1', { clientMessageId: 'm1', body: 'Hi', attachmentIds: [], threadRootId: null, alsoInConversation: false, failed: true });
    stop = watchServer(b, 'ben', connection(b).realtime);
    await settle();
    expect(unreadCounts.current()[b]).toBe(3);
    expect(accountOn(b).copy.list()?.map((c) => c.id)).toEqual(['c1']);
    expect(accountOn(a).copy.list()).toBeNull();
    expect(calls).toContain(`POST ${b}/api/v1/conversations/c1/messages`);
    expect(unsentOn(b, 'ben').store.allOutbox()).toEqual([]);
    expect(calls).toContain(`POST ${b}/api/v1/notifications/devices`);
    expect(calls.filter((c) => c.includes(a))).toEqual([]);
  });

  it('shows its messages with the name and address of the server', async () => {
    const { realtime, tell } = connection(b);
    stop = watchServer(b, 'ben', realtime);
    await settle();
    tell('MessageCreated', { eventId: 'e1', conversationId: 'c1', entry: { id: 'm2', sequence: 5, body: 'Lunch?', actor: { id: 'eva', displayName: 'Eva' }, threadRootId: null } });
    expect(shown.mock.calls[0]?.[0].content).toMatchObject({ title: 'Eva', subtitle: 'b.example.org', body: 'Lunch?', data: { address: b, conversationId: 'c1' } });
  });

  it('notices an ended session, without touching the other server or what waits', async () => {
    accountOn(a).copy.saveList([chat('x')]);
    unsentOn(b, 'ben').store.queue('c2', { clientMessageId: 'm3', body: 'Later', attachmentIds: [], threadRootId: null, alsoInConversation: false, failed: true });
    refuse = b;
    stop = watchServer(b, 'ben', connection(b).realtime);
    await settle();
    expect(servers.find(b)).toMatchObject({ ended: true, person: { id: 'ben' } });
    expect(accountOn(b).copy.lastUser(b)).toBeNull();
    expect(unsentOn(b, 'ben').store.allOutbox()).toHaveLength(1);
    expect(servers.find(a)?.ended).toBe(false);
    expect(accountOn(a).copy.list()).toHaveLength(1);
    unsentOn(b, 'ben').store.clear();
  });
});

describe('a notification button', () => {
  it('acts for the person on the server of the notification', async () => {
    expect((await acting(b))?.api.baseUrl).toBe(b);
    expect((await acting(b))?.store).toBe(unsentOn(b, 'ben').store);
    expect((await acting())?.api.baseUrl).toBe(a);
    expect(await acting('https://removed.example.org')).toBeNull();
  });
});

describe('leaving a server', () => {
  it('signs out of that one only', async () => {
    unsentOn(a, 'ana').store.setDraft('c1', { body: 'Draft' });
    unsentOn(b, 'ben').store.setDraft('c1', { body: 'Draft' });
    await signOutOf(b);
    expect(servers.find(b)).toMatchObject({ person: null, used: true });
    expect(servers.current().leaving).toEqual([]);
    expect(calls).toContain(`POST ${b}/api/v1/auth/logout`);
    expect(unsentOn(b, 'ben').store.drafts()).toEqual({});
    expect(unsentOn(a, 'ana').store.draft('c1')?.body).toBe('Draft');
    expect(await acting(b)).toBeNull();
    expect((await acting(a))?.api.baseUrl).toBe(a);
  });

  it('removes one at once, and tells it later when it cannot be reached', async () => {
    offline = b;
    removeServer(b);
    expect(servers.current().servers.map((s) => s.address)).toEqual([a]);
    await settle();
    expect(servers.current().leaving).toEqual([b]);
  });
});
