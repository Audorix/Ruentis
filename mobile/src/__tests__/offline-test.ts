import type { ConversationEntryResponse, ConversationSummaryResponse, CurrentUserResponse } from '@contracts';
import { ApiClient, ApiError } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { isRetryable } from '../localStore';
import { keepChats, keepMessages, OfflineCopy, type Folder } from '../offline';
import { answerWithin, checkSession } from '../sessionCheck';
import { mergeHistory } from '../timeline';

jest.mock('expo-file-system', () => ({}));

const server = 'https://chat.example.com';
const day = 86_400_000;
const user = (id: string) => ({ id, email: `${id}@example.org`, displayName: id }) as CurrentUserResponse;
const chat = (id: string) => ({ id, type: 'direct', title: id }) as ConversationSummaryResponse;
const entry = (sequence: number, more = {}) => ({ id: `m${sequence}`, sequence, version: 1, ...more }) as ConversationEntryResponse;
const memory = () => {
  const files = new Map<string, string>();
  const folder: Folder = {
    read: (name) => files.get(name) ?? null,
    write: (name, text) => void files.set(name, text),
    remove: (name) => void files.delete(name),
    clear: () => files.clear(),
  };
  return { files, folder };
};

describe('OfflineCopy', () => {
  it('keeps the account, list, blocked people and newest messages for the next start', () => {
    const { folder } = memory();
    const copy = new OfflineCopy(folder);
    copy.confirm(server, user('ana'), 0);
    copy.setBlocked(['ben']);
    copy.saveList([chat('c1')]);
    copy.saveChat('c1', Array.from({ length: 60 }, (_, i) => entry(i + 1)));

    const next = new OfflineCopy(folder);
    expect(next.lastUser(server, day)?.id).toBe('ana');
    expect(next.blocked()).toEqual(['ben']);
    expect(next.list()?.map((c) => c.id)).toEqual(['c1']);
    expect(next.chat('c1')).toHaveLength(keepMessages);
    expect(next.chat('c1')?.at(-1)?.id).toBe('m60');
    expect(next.chat('c2')).toBeNull();
  });

  it.each([
    ['14 days without the server', server, 14.1 * day],
    ['the clock was set back', server, -2 * day],
    ['another server was chosen', 'https://other.example.com', day],
  ])('erases everything after: %s', (_, at, now) => {
    const { files, folder } = memory();
    const copy = new OfflineCopy(folder);
    copy.confirm(server, user('ana'), 0);
    copy.saveList([chat('c1')]);
    expect(copy.lastUser(at, now)).toBeNull();
    expect(files.size).toBe(0);
  });

  it('never shows one person the chats of another, and keeps nothing after the session ended', () => {
    const { files, folder } = memory();
    const copy = new OfflineCopy(folder);
    copy.confirm(server, user('ana'));
    copy.saveList([chat('c1')]);
    copy.saveChat('c1', [entry(1)]);
    copy.confirm(server, user('ben'));
    expect(copy.list()).toBeNull();
    expect(copy.chat('c1')).toBeNull();

    copy.clear();
    // A screen that is closing still saves.
    copy.saveChat('c1', [entry(1)]);
    copy.saveList([chat('c1')]);
    copy.setBlocked(['x']);
    expect(files.size).toBe(0);
  });

  it('keeps the chats opened last, and erases those the person is no longer in', () => {
    const { files, folder } = memory();
    const copy = new OfflineCopy(folder);
    copy.confirm(server, user('ana'));
    for (let i = 0; i < keepChats + 2; i++) copy.saveChat(`c${i}`, [entry(1)]);
    copy.saveChat('c2', [entry(2)]);
    copy.saveChat('new', [entry(1)]);
    expect([copy.chat('c0'), copy.chat('c1'), copy.chat('c3')]).toEqual([null, null, null]);
    expect(copy.chat('c2')).toHaveLength(1);
    copy.saveList([chat('c2')]);
    expect([...files.keys()].sort()).toEqual(['account.json', 'chat-c2.json', 'list.json']);
  });

  it('starts empty from a damaged file', () => {
    const { files, folder } = memory();
    files.set('account.json', '{"form');
    expect(new OfflineCopy(folder).lastUser(server)).toBeNull();
  });
});

describe('checkSession', () => {
  const answering = (answer: () => Response) => new ApiClient(server, (async () => answer()) as unknown as typeof fetch);
  const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

  it('takes only a clear answer of the server as an ended session', async () => {
    expect(await checkSession(answering(() => json(200, user('ana'))))).toMatchObject({ state: 'user', user: { id: 'ana' } });
    expect(await checkSession(answering(() => new Response(null, { status: 401 })))).toEqual({ state: 'ended' });
    expect(await checkSession(answering(() => json(503, {})))).toEqual({ state: 'unknown' });
    // A Wi-Fi sign-in page.
    expect(await checkSession(answering(() => new Response('<html>', { status: 200, headers: { 'content-type': 'text/html' } })))).toEqual({ state: 'unknown' });
    expect(
      await checkSession(
        answering(() => {
          throw new TypeError('Network request failed');
        }),
      ),
    ).toEqual({ state: 'unknown' });
  });

  it('never takes a Wi-Fi sign-in page for an answer', async () => {
    const api = answering(() => new Response('<html>', { status: 200, headers: { 'content-type': 'text/html; charset=utf-8' } }));
    // Otherwise the chat list would be empty, and a waiting message would count as sent.
    await expect(knockTwice.conversations(api)).rejects.toMatchObject({ kind: 'network' });
  });

  it('does not wait long for a slow connection', async () => {
    expect(await answerWithin(new Promise(() => undefined), 10)).toEqual({ state: 'unknown' });
    expect(await answerWithin(Promise.resolve({ state: 'ended' }), 1000)).toEqual({ state: 'ended' });
  });

  it('tells the app about every answer, and sends a refused message again after signing in', async () => {
    const api = answering(() => new Response(null, { status: 401 }));
    const seen: number[] = [];
    api.onAnswer = (status) => seen.push(status);
    await expect(api.get('/x')).rejects.toThrow();
    expect(seen).toEqual([401]);
    expect(isRetryable(new ApiError('http', { status: 401 }))).toBe(true);
  });
});

describe('mergeHistory', () => {
  const ids = (list: readonly ConversationEntryResponse[]) => list.map((e) => e.sequence);

  it('replaces the kept copy, so a message deleted meanwhile does not stay', () => {
    const kept = [entry(1), entry(2, { body: 'old' }), entry(3)];
    const live = entry(6);
    const result = mergeHistory([...kept, live], { items: [entry(2, { body: 'new', version: 2 }), entry(5)], hasMore: true }, new Set(kept.map((e) => e.id)));
    expect(ids(result.entries)).toEqual([2, 5, 6]);
    expect(result.entries[0]?.body).toBe('new');
    expect(result.restart).toBe(true);
  });

  it('keeps older pages after a short break, and leaves no gap after a long one', () => {
    const shown = [entry(1), entry(2), entry(3)];
    expect(mergeHistory(shown, { items: [entry(3), entry(4)], hasMore: true }, null)).toMatchObject({ restart: false, entries: [{ sequence: 1 }, { sequence: 2 }, { sequence: 3 }, { sequence: 4 }] });
    const far = mergeHistory(shown, { items: [entry(90), entry(91)], hasMore: true }, null);
    expect(far.restart).toBe(true);
    expect(ids(far.entries)).toEqual([90, 91]);
  });
});
