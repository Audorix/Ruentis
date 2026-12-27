import { linksIn, parseBlocks, parseInline, toPlainText } from '@shared/messageFormat';
import { insertMention, matchingCandidates, mentionQuery, type MentionCandidate } from '@shared/mentionRules';
import { ApiClient } from '../api/client';
import { LocalStore } from '../localStore';
import { caretAfter, mentionedIds } from '../mentions';
import { Outbox } from '../outbox';
import { excerpt } from '../search';

jest.mock('expo-file-system', () => ({}));

const person = (id: string, label: string): MentionCandidate => ({ id, label, kind: 'user' });
const people = [person('1', 'Ana'), person('2', 'Ana Diaz'), person('3', 'José'), person('4', 'Sam'), person('5', 'Sam')];
const none = new Map<string, string>();

describe('message format', () => {
  it('finds formatting, links and mentions inside each other', () => {
    expect(parseInline('**bold _both_** ~~x~~ `a*b*`')).toEqual([
      { kind: 'strong', children: ['bold ', { kind: 'em', children: ['both'] }] },
      ' ',
      { kind: 'del', children: ['x'] },
      ' ',
      { kind: 'code', text: 'a*b*' },
    ]);
    expect(parseInline('@Ana Diaz, hi', { names: ['Ana', 'Ana Diaz'], self: 'Ana Diaz' })[0]).toEqual({ kind: 'mention', name: 'Ana Diaz', self: true });
    expect(parseInline('snake_case_name 2*3*4')).toEqual(['snake_case_name 2*3*4']);
  });

  it('splits text into code, quotes, lists and paragraphs', () => {
    expect(parseBlocks('Hi\n> q\n- a\n- b\n1. c\n```ts\n**x**\n```').map((b) => b.kind)).toEqual(['text', 'quote', 'list', 'list', 'code']);
  });

  it('lists only safe addresses, once each and not from code', () => {
    expect(linksIn('**[docs](https://a.example/x)** https://b.example. https://b.example [no](javascript:alert(1))\n- mailto [m](mailto:x@y.example)\n```\nhttps://c.example\n```')).toEqual([
      'https://a.example/x',
      'https://b.example/',
      'mailto:x@y.example',
    ]);
  });

  it('shows previews without the markers', () => {
    expect(toPlainText('**Hi** `x`')).toBe('Hi x');
    expect(excerpt('> **Budget** is\n_final_', ['budget'])).toBe('Budget is final');
  });
});

describe('mentions', () => {
  it('suggests after @ at the caret, best match first', () => {
    expect(mentionQuery('Hi @jo there', 6)).toEqual({ text: 'jo', start: 3, caret: 6 });
    expect(mentionQuery('mail a@b', 8)).toBeNull();
    expect(matchingCandidates(people, { text: 'jose', start: 0, caret: 5 }).map((c) => c.id)).toEqual(['3']);
    expect(insertMention('Hi @jo there', { text: 'jo', start: 3, caret: 6 }, people[2]!)).toEqual({ text: 'Hi @José there', caret: 9 });
  });

  it('sends the message without the mention when the person has left', async () => {
    const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
    const sent: unknown[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      const { mentionUserIds } = JSON.parse(String(init!.body)) as { mentionUserIds: string[] };
      sent.push(mentionUserIds);
      return mentionUserIds.length ? json(400, { code: 'validation_failed', errors: { mentionUserIds: ['mention_invalid'] } }) : json(201, { id: 'm2', sequence: 2 });
    }) as unknown as typeof fetch);
    const store = new LocalStore({ read: () => null, write: () => undefined });
    await new Outbox(store, api).send('c1', { clientMessageId: 'k', body: '@Ana hi', attachmentIds: [], mentionUserIds: ['1'], threadRootId: null, alsoInConversation: false });
    expect(sent).toEqual([['1'], []]);
    expect(store.outbox('c1')).toEqual([]);
  });

  it('finds the caret from what changed', () => {
    expect(caretAfter('Hi', 'Hi @')).toBe(4);
    expect(caretAfter('Hi  there', 'Hi @ there')).toBe(4);
    expect(caretAfter('Hi @jo there', 'Hi @j there')).toBe(5);
    expect(caretAfter('abc', '')).toBe(0);
  });

  it('knows who is mentioned, also in a draft from before', () => {
    expect(mentionedIds('@Ana Diaz and (@José)', people, none)).toEqual(['2', '3']);
    expect(mentionedIds('@Anabel, x@Ana', people, none)).toEqual([]);
    // Two people with one name: only the one picked.
    expect(mentionedIds('@Sam', people, none)).toEqual([]);
    expect(mentionedIds('@Sam', people, new Map([['Sam', '5']]))).toEqual(['5']);
    expect(mentionedIds('Hi', people, new Map([['Sam', '5']]))).toEqual([]);
  });
});
