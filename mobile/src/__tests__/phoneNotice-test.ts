import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { actingServer } from '../noticeServer';
import { forgetPhoneKey, phoneKeyFor, readPhoneKeys } from '../phoneKey';
import { clearUnknownNotices, noticeId, showNotice } from '../phoneNotice';
import { servers } from '../servers';

const mockSaved = new Map<string, string>();
jest.mock('expo-secure-store', () => ({
  AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY: 1,
  getItemAsync: jest.fn(async (name: string) => mockSaved.get(name) ?? null),
  setItemAsync: jest.fn(async (name: string, value: string) => void mockSaved.set(name, value)),
  deleteItemAsync: jest.fn(async (name: string) => void mockSaved.delete(name)),
  getItem: (name: string) => mockSaved.get(name) ?? null,
  setItem: (name: string, value: string) => void mockSaved.set(name, value),
}));
jest.mock('expo-crypto', () => ({ getRandomBytesAsync: jest.fn(async (n: number) => Uint8Array.from({ length: n }, () => Math.floor(Math.random() * 256))), CryptoDigestAlgorithm: { SHA256: 'SHA-256' }, digestStringAsync: jest.fn(async (_: string, text: string) => mockHash(text)) }));
const mockHash = (text: string) => (jest.requireActual('crypto') as { createHash(name: string): { update(text: string): { digest(form: string): string } } }).createHash('sha256').update(text).digest('hex');
jest.mock('expo-notifications', () => ({ scheduleNotificationAsync: jest.fn(async () => 'shown'), getPresentedNotificationsAsync: jest.fn(), dismissNotificationAsync: jest.fn(async () => undefined) }));

const server = 'https://chat.example.org';
const other = 'https://other.example.org';
const from = (id: string, number = 's1') => ({ server: number, id });
const shown = jest.mocked(Notifications.scheduleNotificationAsync);
const ask = jest.fn();
const answer = (status: number, body: unknown = {}) => ({ status, ok: status === 200, json: async () => body });
const message = (over = {}) => ({
  title: 'Ana', body: 'Lunch?', url: '/conversations?id=c1', tag: 'c1', conversationId: 'c1', sequence: 5, threadRootId: null, unread: 2, unreadTotal: 7, ...over,
});

beforeEach(async () => {
  mockSaved.clear();
  shown.mockClear();
  ask.mockReset();
  globalThis.fetch = ask;
  await phoneKeyFor(server);
});

describe('the key of the phone', () => {
  it('stays the same for a server and is new for another', async () => {
    const key = await phoneKeyFor(server);
    expect(key).toMatch(/^[0-9a-f]{64}$/);
    expect(await phoneKeyFor(server)).toBe(key);
    expect(await phoneKeyFor(other)).not.toBe(key);
    await forgetPhoneKey(server);
    expect((await readPhoneKeys()).map((k) => k.server)).toEqual([other]);
    await forgetPhoneKey(other);
    expect(await readPhoneKeys()).toEqual([]);
  });

  it('keeps one for each server when several register at once, with the number at the gateway', async () => {
    await forgetPhoneKey(server);
    const [a, b] = await Promise.all([phoneKeyFor(server, 's1'), phoneKeyFor(other)]);
    await phoneKeyFor(other, 's2');
    expect(await readPhoneKeys()).toEqual([
      { server, key: a, gateway: 's1', source: mockHash(a!).slice(0, 16) },
      { server: other, key: b, gateway: 's2', source: mockHash(b!).slice(0, 16) },
    ]);
  });

  it('is left out when the phone cannot keep it', async () => {
    await forgetPhoneKey(server);
    jest.mocked(SecureStore.setItemAsync).mockRejectedValueOnce(new Error('no keychain'));
    expect(await phoneKeyFor(server)).toBeUndefined();
  });
});

describe('a notification from the gateway', () => {
  it('is known by its two numbers', () => {
    expect(noticeId({ server: 's1', id: 'abcd_EFG-1', dataString: null })).toBe('abcd_EFG-1');
    expect(noticeId({ title: 'Ana', message: 'Hi', url: '/conversations?id=c1' })).toBeNull();
    expect(noticeId({ server: 's1', id: '../../users/me' })).toBeNull();
    expect(noticeId(null)).toBeNull();
  });

  it('shows what the server says, with the buttons of a message', async () => {
    ask.mockResolvedValue(answer(200, message()));
    await showNotice(from('notice-1'));
    const [url, request] = ask.mock.calls[0];
    expect(url).toBe(`${server}/api/v1/notifications/phone/notice-1`);
    expect(request.headers['X-Ruentis-Phone-Key']).toBe(await phoneKeyFor(server));
    expect(shown).toHaveBeenCalledWith({
      identifier: 'c1',
      content: { title: 'Ana', body: 'Lunch?', data: { address: server, url: '/conversations?id=c1', tag: 'c1', conversationId: 'c1', sequence: 5 }, categoryIdentifier: 'message', badge: 2 },
      trigger: { channelId: 'messages' },
    });
  });

  it('never puts an older message over a newer one', async () => {
    ask.mockResolvedValueOnce(answer(200, message({ tag: 'c2', sequence: 9 }))).mockResolvedValueOnce(answer(200, message({ tag: 'c2', sequence: 8 })));
    await showNotice(from('notice-2'));
    await showNotice(from('notice-3'));
    expect(shown).toHaveBeenCalledTimes(1);
  });

  it('says "New message" when the server cannot be reached', async () => {
    ask.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(answer(502));
    await showNotice(from('notice-4'), 2, 0);
    expect(ask).toHaveBeenCalledTimes(2);
    expect(shown.mock.calls[0]?.[0].content).toEqual({ title: 'Ruentis', body: 'New message' });
  });

  it('takes only "New message" away when the app opens', async () => {
    const presented = (identifier: string, data: unknown) => ({ request: { identifier, content: { data } } });
    const list = [presented('ruentis-new', {}), presented('apple-1', { server: 's1', id: 'notice-7' }), presented('c1', { url: '/conversations?id=c1' })];
    jest.mocked(Notifications.getPresentedNotificationsAsync).mockResolvedValueOnce(list as never);
    await clearUnknownNotices();
    expect(jest.mocked(Notifications.dismissNotificationAsync).mock.calls).toEqual([['ruentis-new'], ['apple-1']]);
  });

  it('shows nothing for a deleted message, or after signing out', async () => {
    ask.mockResolvedValue(answer(404));
    await showNotice(from('notice-5'), 2, 0);
    expect(ask).toHaveBeenCalledTimes(1);
    await forgetPhoneKey(server);
    await showNotice(from('notice-6'), 2, 0);
    expect(ask).toHaveBeenCalledTimes(1);
    expect(shown).not.toHaveBeenCalled();
  });

  it('asks the server it names, and each of them while the number is not known (Phase 128)', async () => {
    await phoneKeyFor(other, 's2');
    ask.mockImplementation(async (url: string) => (url.startsWith(other) ? answer(200, message({ tag: 'c9' })) : answer(404)));
    await showNotice(from('notice-7', 's2'));
    expect(ask).toHaveBeenCalledTimes(1);
    await showNotice(from('notice-8', 's3'));
    expect(ask).toHaveBeenCalledTimes(3);
    // Each server gets its own secret only.
    for (const [url, request] of ask.mock.calls) expect(request.headers['X-Ruentis-Phone-Key']).toBe(await phoneKeyFor(url.startsWith(other) ? other : server));
    expect(shown.mock.calls.map(([n]) => n.content.data?.address)).toEqual([other, other]);
  });

  it('says "New message" when the only server that could know does not answer', async () => {
    await phoneKeyFor(other, 's2');
    ask.mockImplementation(async (url: string) => (url.startsWith(other) ? Promise.reject(new Error('offline')) : answer(404)));
    await showNotice(from('notice-9', 's2'), 1, 0);
    await showNotice(from('notice-9', 's3'), 1, 0);
    expect(shown.mock.calls.map(([n]) => [n.content.body, n.content.data])).toEqual([['New message', { address: other }], ['New message', undefined]]);
  });
});

describe('whose notification it is', () => {
  it('is read from the address, the secret or the number at the gateway', async () => {
    await phoneKeyFor(server, 's1');
    await phoneKeyFor(other, 's2');
    const keys = await readPhoneKeys();
    servers.open(server);
    servers.signedIn(server, { id: 'a', email: 'a@example.org', displayName: 'A' });
    // With one server, an unknown secret can only be an older one of it.
    expect(actingServer({ source: 'forgotten' }, keys)).toBe(server);
    servers.open(other);
    servers.signedIn(other, { id: 'b', email: 'b@example.org', displayName: 'B' });
    servers.open(server);
    expect(actingServer({ address: other }, keys)).toBe(other);
    expect(actingServer({ source: keys[1]!.source, url: '/x' }, keys)).toBe(other);
    expect(actingServer(from('notice-1', 's2'), keys)).toBe(other);
    expect(actingServer({ source: 'forgotten' }, keys)).toBeNull();
    // A server older than 2.1 does not say.
    expect(actingServer({ url: '/conversations?id=c1' }, keys)).toBe(server);
  });
});
