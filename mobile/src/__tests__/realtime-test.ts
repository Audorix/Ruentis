import { HubConnectionState } from '@microsoft/signalr';
import { Realtime, type HubLike } from '../realtime/realtime';

function fakeHub() {
  const handlers = new Map<string, (...args: unknown[]) => void>();
  let reconnected: (() => Promise<void> | void) | undefined;
  const invoke = jest.fn(async () => undefined);
  const hub = {
    state: HubConnectionState.Disconnected,
    start: jest.fn(async () => {
      hub.state = HubConnectionState.Connected;
    }),
    stop: jest.fn(async () => undefined),
    on: (name: string, handler: (...args: unknown[]) => void) => void handlers.set(name, handler),
    invoke,
    onreconnecting: () => undefined,
    onreconnected: (cb: () => void) => void (reconnected = cb),
    onclose: () => undefined,
  };
  return { hub: hub as unknown as HubLike, handlers, invoke, reconnect: () => reconnected?.(), url: '' };
}

describe('Realtime', () => {
  it('connects to the hub on the server, drops duplicate events and rejoins after a reconnect', async () => {
    const fake = fakeHub();
    let url = '';
    const realtime = new Realtime('https://chat.example.com', (u) => {
      url = u;
      return fake.hub;
    });
    const seen: string[] = [];
    let reconnects = 0;
    realtime.onMessage((type, event) => seen.push(`${type} ${event.entry.id}`));
    realtime.onReconnected(() => reconnects++);
    await realtime.start();
    expect(url).toBe('https://chat.example.com/hubs/chat');
    await realtime.join('c1');
    expect(fake.invoke).toHaveBeenCalledWith('JoinConversation', 'c1');

    const event = { eventId: 'e1', conversationId: 'c1', entry: { id: 'm1' } };
    fake.handlers.get('MessageCreated')!(event);
    fake.handlers.get('MessageCreated')!(event);
    expect(seen).toEqual(['MessageCreated m1']);

    fake.invoke.mockClear();
    await fake.reconnect();
    expect(fake.invoke).toHaveBeenCalledWith('JoinConversation', 'c1');
    expect(reconnects).toBe(1);
  });

  it('says when contacts or requests changed', async () => {
    const fake = fakeHub();
    const realtime = new Realtime('https://x', () => fake.hub);
    let changes = 0;
    const off = realtime.onContactsChanged(() => changes++);
    await realtime.start();
    fake.handlers.get('ContactsChanged')!({ version: 1 });
    off();
    fake.handlers.get('ContactsChanged')!({ version: 1 });
    expect(changes).toBe(1);
  });

  it('says when invitations changed', async () => {
    const fake = fakeHub();
    const realtime = new Realtime('https://x', () => fake.hub);
    let changes = 0;
    const off = realtime.onInvitationsChanged(() => changes++);
    await realtime.start();
    fake.handlers.get('InvitationsChanged')!({ version: 1 });
    off();
    fake.handlers.get('InvitationsChanged')!({ version: 1 });
    expect(changes).toBe(1);
  });

  it('passes reaction changes on', async () => {
    const fake = fakeHub();
    const realtime = new Realtime('https://x', () => fake.hub);
    const seen: string[] = [];
    const off = realtime.onReaction((e) => seen.push(`${e.messageId} ${e.reactions.length}`));
    await realtime.start();
    fake.handlers.get('ReactionChanged')!({ version: 1, conversationId: 'c1', messageId: 'm1', reactions: [{ emoji: '👍', count: 1, userIds: ['u1'] }] });
    off();
    fake.handlers.get('ReactionChanged')!({ version: 1, conversationId: 'c1', messageId: 'm1', reactions: [] });
    expect(seen).toEqual(['m1 1']);
  });

  describe('without a connection (Phase 133)', () => {
    beforeEach(() => jest.useFakeTimers());
    afterEach(() => jest.useRealTimers());

    it('keeps trying after an offline start, then lets the screens reload', async () => {
      const fake = fakeHub();
      const start = fake.hub.start as jest.Mock;
      start.mockRejectedValueOnce(new Error('offline')).mockRejectedValueOnce(new Error('offline'));
      const realtime = new Realtime('https://x', () => fake.hub);
      let lost = 0;
      let reloads = 0;
      realtime.onLost(() => lost++);
      realtime.onReconnected(() => reloads++);
      await realtime.join('c1');
      await realtime.start();
      expect([realtime.status, lost]).toEqual(['disconnected', 1]);
      await jest.advanceTimersByTimeAsync(3000);
      expect([start.mock.calls.length, lost, reloads]).toEqual([2, 2, 0]);

      // Another call got through: no need to wait for the next turn.
      realtime.retryNow();
      expect(start).toHaveBeenCalledTimes(2); // too soon after the last try
      await jest.advanceTimersByTimeAsync(5000);
      realtime.retryNow();
      await jest.advanceTimersByTimeAsync(0);
      expect([realtime.status, start.mock.calls.length, reloads]).toEqual(['connected', 3, 1]);
      expect(fake.invoke).toHaveBeenCalledWith('JoinConversation', 'c1');
      await jest.advanceTimersByTimeAsync(60000);
      expect(start).toHaveBeenCalledTimes(3);
    });

    it('stays closed while a two-step rule holds the person back, also in the foreground', async () => {
      const fake = fakeHub();
      const start = fake.hub.start as jest.Mock;
      const realtime = new Realtime('https://x', () => fake.hub);
      let reloads = 0;
      realtime.onReconnected(() => reloads++);
      await realtime.hold();
      await realtime.start();
      await realtime.pause();
      await realtime.resume();
      expect(start).not.toHaveBeenCalled();
      await realtime.release();
      expect([realtime.status, start.mock.calls.length, reloads]).toEqual(['connected', 1, 1]);
      await realtime.release();
      expect(start).toHaveBeenCalledTimes(1);
    });

    it('stops trying in the background and after signing out', async () => {
      const fake = fakeHub();
      const start = fake.hub.start as jest.Mock;
      start.mockRejectedValue(new Error('offline'));
      const realtime = new Realtime('https://x', () => fake.hub);
      await realtime.start();
      await realtime.pause();
      await jest.advanceTimersByTimeAsync(60000);
      expect(start).toHaveBeenCalledTimes(1);
      await realtime.resume();
      await realtime.stop();
      await jest.advanceTimersByTimeAsync(60000);
      expect(start).toHaveBeenCalledTimes(2);
    });
  });
});
