import type { ConversationDetailResponse } from '@contracts';
import { HubConnectionState } from '@microsoft/signalr';
import { conversationFace, drawnFace, initialsOf } from '../faces';
import { receiptText, typingText } from '../i18n';
import { Realtime, type HubLike } from '../realtime/realtime';
import { Deliveries, receiptOf, withReceipt } from '../receipts';
import { heardTyping, stillTyping, TypingSignal } from '../typing';

const person = (id: string, delivered: number, read: number) =>
  ({ user: { id, displayName: id, avatar: { initials: id[0] } }, role: 'member', joinedAtUtc: '', lastDeliveredSequence: delivered, lastReadSequence: read }) as ConversationDetailResponse['participants'][number];

describe('faces', () => {
  it.each(['identicon', 'lorelei', 'pixel-art', 'shapes', 'thumbs'])('draws a %s picture, the same one for the same seed', (style) => {
    const svg = drawnFace(style, 'seed-1')!;
    expect(svg).toMatch(/^<svg/);
    expect(svg).not.toContain('<metadata');
    expect(drawnFace(style, 'seed-1')).toBe(svg);
    expect(drawnFace(style, 'seed-2')).not.toBe(svg);
  });

  it('draws a style the web took away with its successor, and leaves unknown ones to the initials', () => {
    expect(drawnFace('open-peeps', 'a')).toBe(drawnFace('lorelei', 'a'));
    expect(drawnFace('from-the-future', 'a')).toBeNull();
    expect(drawnFace('constructor', 'a')).toBeNull();
  });

  it('stands for a conversation', () => {
    const ana = { id: 'ana', displayName: 'Ana', avatar: { initials: 'A' } };
    expect(conversationFace({ id: 'c', type: 'direct', title: 'Ana', counterpart: ana })).toBe(ana);
    expect(conversationFace({ id: 'c', type: 'group', title: 'blue team x', counterpart: null }).avatar.initials).toBe('BT');
    expect(conversationFace({ id: 'c', type: 'channel', title: 'general', counterpart: null }).avatar.initials).toBe('#');
    expect(initialsOf('😀 party')).toBe('😀P');
    expect(initialsOf(' ')).toBe('?');
  });
});

describe('receipts', () => {
  const detail = { participants: [person('me', 9, 9), person('ana', 5, 3), person('ben', 4, 0)] } as ConversationDetailResponse;
  const all = detail.participants;

  it('says how far a message got, in a chat of two and in a group', () => {
    const two = all.slice(0, 2);
    expect([3, 5, 6].map((sequence) => receiptText(receiptOf({ sequence }, two, 'me', 'direct'), 'en'))).toEqual(['Read', 'Delivered', 'Sent']);
    expect([3, 4, 5, 6].map((sequence) => receiptText(receiptOf({ sequence }, all, 'me', 'group'), 'en'))).toEqual(['Read by 1 of 2', 'Delivered to 2 of 2', 'Delivered to 1 of 2', 'Sent']);
    expect(receiptText(receiptOf({ sequence: 3 }, two, 'me', 'group'), 'es')).toBe('Leído por 1 de 1');
    expect(receiptText(receiptOf({ sequence: 1 }, [all[0]!], 'me', 'direct'), 'en')).toBe('Sent');
    const bot = person('bot', 9, 9);
    bot.user.bot = true;
    expect(receiptText(receiptOf({ sequence: 3 }, [...all, bot], 'me', 'group'), 'en')).toBe('Read by 1 of 2');
    expect(receiptText(receiptOf({ sequence: 3 }, [all[0]!, bot], 'me', 'direct'), 'en')).toBe('Read');
  });

  it('only moves forward, and reading includes receiving', () => {
    const event = { conversationId: 'c', userId: 'ben', sequence: 6 };
    const read = withReceipt(detail, 'MessageRead', event);
    expect(read.participants[2]).toMatchObject({ lastDeliveredSequence: 6, lastReadSequence: 6 });
    expect(withReceipt(read, 'MessageDelivered', { ...event, sequence: 2 })).toBe(read);
    expect(withReceipt(read, 'MessageDelivered', { ...event, sequence: 8 }).participants[2]).toMatchObject({ lastDeliveredSequence: 8, lastReadSequence: 6 });
    expect(withReceipt(detail, 'MessageRead', { ...event, userId: 'stranger' })).toBe(detail);
  });
});

describe('telling that messages arrived', () => {
  beforeEach(() => jest.useFakeTimers());
  afterEach(() => jest.useRealTimers());
  const entry = (sequence: number, author = 'ana') => ({ sequence, actor: { id: author } }) as never;
  const chat = (id: string, lastSequence: number, unreadCount = 1) => ({ id, lastSequence, lastReadSequence: 0, unreadCount });

  it('tells the newest of each chat once, and not about your own', async () => {
    const tell = jest.fn(async () => undefined);
    const deliveries = new Deliveries(tell, 'me');
    deliveries.arrived({ conversationId: 'a', entry: entry(4) });
    deliveries.arrived({ conversationId: 'a', entry: entry(5) });
    deliveries.arrived({ conversationId: 'b', entry: entry(9, 'me') });
    deliveries.listed([chat('a', 5), chat('c', 7), chat('d', 2, 0)]);
    await jest.advanceTimersByTimeAsync(600);
    expect(tell.mock.calls).toEqual([['a', 5], ['c', 7]]);
    deliveries.listed([chat('a', 5), chat('c', 8)]);
    await jest.advanceTimersByTimeAsync(600);
    expect(tell.mock.calls.slice(2)).toEqual([['c', 8]]);
  });

  it('tells it again after a failure, and nothing after signing out', async () => {
    const tell = jest.fn(async (): Promise<unknown> => undefined).mockRejectedValueOnce(new Error('offline'));
    const deliveries = new Deliveries(tell, 'me');
    deliveries.listed([chat('a', 5)]);
    await jest.advanceTimersByTimeAsync(600);
    deliveries.listed([chat('a', 5)]);
    await jest.advanceTimersByTimeAsync(600);
    expect(tell).toHaveBeenCalledTimes(2);
    deliveries.listed([chat('a', 6)]);
    deliveries.stop();
    await jest.advanceTimersByTimeAsync(600);
    expect(tell).toHaveBeenCalledTimes(2);
  });
});

describe('typing', () => {
  const at = Date.parse('2026-01-01T00:00:00Z');
  const event = (isTyping: boolean) => ({ conversationId: 'c', userId: 'ana', isTyping, expiresAtUtc: isTyping ? '2026-01-01T00:00:06Z' : null });

  it('lasts until the server says it ended, because it says only once that somebody writes', () => {
    const typing = heardTyping({}, event(true), at);
    expect(stillTyping(typing, at + 60_000)).toBe(typing);
    expect(heardTyping(typing, event(false), at + 60_000)).toEqual({});
    expect(stillTyping(typing, at + 120_000)).toEqual({});
  });

  it('is told at once, every few seconds, and when the text is gone', () => {
    let now = at;
    const told: boolean[] = [];
    const signal = new TypingSignal((typing) => told.push(typing), () => now);
    signal.stop();
    signal.changed('H');
    signal.changed('He');
    expect(told).toEqual([true]);
    now += 3000;
    signal.changed('Hel');
    expect(told).toEqual([true, true]);
    signal.changed(' ');
    signal.stop();
    expect(told).toEqual([true, true, false]);
  });

  it('reads well for one and for several', () => {
    expect(typingText(['Ana'], 'en')).toBe('Ana is typing…');
    expect(typingText(['Ana', 'Ben'], 'es')).toBe('2 personas están escribiendo…');
  });
});

describe('who is online', () => {
  it('starts with those the server names, follows changes, and forgets them without a connection', async () => {
    const handlers = new Map<string, (event: unknown) => void>();
    const invoke = jest.fn(async (method: string) => (method === 'GetPresence' ? [{ userId: 'ana', status: 'online' }, { userId: 'ben', status: 'offline' }] : undefined));
    const nothing = () => undefined;
    const hub = { state: HubConnectionState.Connected, start: async () => undefined, stop: async () => undefined, on: (name: string, handler: (event: unknown) => void) => void handlers.set(name, handler), invoke, onreconnecting: nothing, onreconnected: nothing, onclose: nothing };
    const realtime = new Realtime('https://x', () => hub as unknown as HubLike);
    let changes = 0;
    realtime.onPresence(() => changes++);
    await realtime.start();
    await Promise.resolve();
    await Promise.resolve();
    expect([...realtime.online]).toEqual(['ana']);
    handlers.get('UserPresenceChanged')!({ userId: 'ben', status: 'online' });
    handlers.get('UserPresenceChanged')!({ userId: 'ben', status: 'online' });
    handlers.get('UserPresenceChanged')!({ userId: 'ana', status: 'offline' });
    expect([...realtime.online]).toEqual(['ben']);
    expect(changes).toBe(3);
    const receipts: unknown[] = [];
    realtime.onReceipt((type, event) => receipts.push([type, event.sequence]));
    handlers.get('MessageRead')!({ conversationId: 'c', userId: 'ana', sequence: 4 });
    expect(receipts).toEqual([['MessageRead', 4]]);
    await realtime.sendTyping('c', true);
    expect(invoke).toHaveBeenCalledWith('SendTypingStatus', 'c', true);
    await realtime.pause();
    expect(realtime.online.size).toBe(0);
  });
});
