import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { forgetPhoneKey, phoneKeyFor, readPhoneKey } from '../phoneKey';
import { clearUnknownNotices, noticeId, showNotice } from '../phoneNotice';

const mockSaved = new Map<string, string>();
jest.mock('expo-secure-store', () => ({
  AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY: 1,
  getItemAsync: jest.fn(async (name: string) => mockSaved.get(name) ?? null),
  setItemAsync: jest.fn(async (name: string, value: string) => void mockSaved.set(name, value)),
  deleteItemAsync: jest.fn(async (name: string) => void mockSaved.delete(name)),
}));
jest.mock('expo-crypto', () => ({ getRandomBytesAsync: jest.fn(async (n: number) => Uint8Array.from({ length: n }, () => Math.floor(Math.random() * 256))) }));
jest.mock('expo-notifications', () => ({ scheduleNotificationAsync: jest.fn(async () => 'shown'), getPresentedNotificationsAsync: jest.fn(), dismissNotificationAsync: jest.fn(async () => undefined) }));

const server = 'https://chat.example.org';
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
    expect(await phoneKeyFor('https://other.example.org')).not.toBe(key);
    await forgetPhoneKey();
    expect(await readPhoneKey()).toBeNull();
  });

  it('is left out when the phone cannot keep it', async () => {
    await forgetPhoneKey();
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
    await showNotice('notice-1');
    const [url, request] = ask.mock.calls[0];
    expect(url).toBe(`${server}/api/v1/notifications/phone/notice-1`);
    expect(request.headers['X-Ruentis-Phone-Key']).toBe(await phoneKeyFor(server));
    expect(shown).toHaveBeenCalledWith({
      identifier: 'c1',
      content: { title: 'Ana', body: 'Lunch?', data: { url: '/conversations?id=c1', tag: 'c1', conversationId: 'c1', sequence: 5 }, categoryIdentifier: 'message', badge: 2 },
      trigger: { channelId: 'messages' },
    });
  });

  it('never puts an older message over a newer one', async () => {
    ask.mockResolvedValueOnce(answer(200, message({ tag: 'c2', sequence: 9 }))).mockResolvedValueOnce(answer(200, message({ tag: 'c2', sequence: 8 })));
    await showNotice('notice-2');
    await showNotice('notice-3');
    expect(shown).toHaveBeenCalledTimes(1);
  });

  it('says "New message" when the server cannot be reached', async () => {
    ask.mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(answer(502));
    await showNotice('notice-4', 2, 0);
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
    await showNotice('notice-5', 2, 0);
    expect(ask).toHaveBeenCalledTimes(1);
    await forgetPhoneKey();
    await showNotice('notice-6', 2, 0);
    expect(ask).toHaveBeenCalledTimes(1);
    expect(shown).not.toHaveBeenCalled();
  });
});
