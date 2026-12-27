import { ApiClient } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { asDeleted, canDelete, canEdit, forwardTargets } from '@/chat/rules';
import { deleteText } from '@/i18n';
import { LocalStore } from '@/localStore';
import { Outbox } from '@/outbox';

const ana = { id: 'ana', displayName: 'Ana', avatar: { initials: 'A' } };
const ben = { id: 'ben', displayName: 'Ben', avatar: { initials: 'B' } };
const sent = '2026-12-27T10:00:00Z';
const at = (minutes: number) => Date.parse(sent) + minutes * 60_000;
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

describe('Message basics (Phase 132)', () => {
  it('allows changing your own message for 15 minutes', () => {
    const mine = { actor: ana, createdAtUtc: sent, deletedAtUtc: null };
    expect(canEdit(mine, 'ana', at(14))).toBe(true);
    expect(canEdit(mine, 'ana', at(15))).toBe(false);
    expect(canEdit(mine, 'ben', at(1))).toBe(false);
    expect(canEdit(mine, undefined, at(1))).toBe(false);
    expect(canEdit({ ...mine, deletedAtUtc: sent }, 'ana', at(1))).toBe(false);
  });

  it('allows deleting your own messages, and those of others to managers of groups and channels', () => {
    const bens = { actor: ben, createdAtUtc: sent, deletedAtUtc: null };
    expect(canDelete(bens, 'ben', { type: 'direct', myRole: 'member' })).toBe(true);
    expect(canDelete(bens, 'ana', { type: 'direct', myRole: 'owner' })).toBe(false);
    expect(canDelete(bens, 'ana', { type: 'group', myRole: 'member' })).toBe(false);
    expect(canDelete(bens, 'ana', { type: 'group', myRole: 'administrator' })).toBe(true);
    expect(canDelete(bens, 'ana', { type: 'channel', myRole: 'owner' })).toBe(true);
    expect(canDelete(bens, 'ana', { type: 'website', myRole: 'owner' })).toBe(false);
    expect(canDelete({ ...bens, deletedAtUtc: sent }, 'ben', null)).toBe(false);
  });

  it('shows a deleted message without its text, files and reactions', () => {
    const entry = { id: 'm1', sequence: 1, kind: 'message', actor: ana, subject: null, text: null, body: 'Secret', createdAtUtc: sent, version: 2, pinned: true, reactions: [{ emoji: '👍', count: 1, userIds: ['ben'] }] } as never;
    expect(asDeleted(entry, sent)).toMatchObject({ id: 'm1', version: 2, body: null, deletedAtUtc: sent, attachments: null, reactions: null, pinned: false });
  });

  it('offers places to forward to, found without accents', () => {
    const place = (title: string, more = {}) => ({ type: 'group' as const, title, archivedAtUtc: null, ...more });
    const all = [place('José Pérez', { type: 'direct' }), place('Team'), place('Visitor 1', { type: 'website' }), place('Old', { type: 'channel', archivedAtUtc: sent })];
    expect(forwardTargets(all, '').map((c) => c.title)).toEqual(['José Pérez', 'Team']);
    expect(forwardTargets(all, ' PEREZ ').map((c) => c.title)).toEqual(['José Pérez']);
  });

  it('says how long a deleted message can be restored', () => {
    expect(deleteText(0, 'en').text).toBe('It is deleted for everyone in the conversation.');
    expect(deleteText(1, 'en').text).toContain('restore it for 1 day.');
    expect(deleteText(30, 'es').text).toContain('restaurarlo durante 30 días.');
  });

  it('keeps the quoted message with a message waiting to be sent', async () => {
    let online = false;
    let body: unknown;
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      if (!online) throw new TypeError('Network request failed');
      body = JSON.parse(String(init!.body));
      return json(201, { id: 'm2', sequence: 2 });
    }) as unknown as typeof fetch);
    let saved: string | null = null;
    const backing = { read: () => saved, write: (text: string | null) => void (saved = text) };
    await new Outbox(new LocalStore(backing), api).send('c1', { clientMessageId: 'k', body: 'Yes', replyToId: 'm1', attachmentIds: [], threadRootId: null, alsoInConversation: false });
    online = true;
    await new Outbox(new LocalStore(backing), api).flush();
    expect(body).toMatchObject({ clientMessageId: 'k', body: 'Yes', replyToId: 'm1' });
  });

  it('sends an answer without its quote when the quoted message is gone', async () => {
    const quotes: unknown[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      const { replyToId } = JSON.parse(String(init!.body)) as { replyToId: string | null };
      quotes.push(replyToId);
      return replyToId ? json(404, { code: 'message_not_found' }) : json(201, { id: 'm2', sequence: 2 });
    }) as unknown as typeof fetch);
    const store = new LocalStore({ read: () => null, write: () => undefined });
    await new Outbox(store, api).send('c1', { clientMessageId: 'k', body: 'Yes', replyToId: 'm1', attachmentIds: [], threadRootId: null, alsoInConversation: false });
    expect(quotes).toEqual(['m1', null]);
    expect(store.outbox('c1')).toEqual([]);
  });

  it('edits, deletes, restores and forwards through the server', async () => {
    const calls: string[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      calls.push(`${init?.method ?? 'GET'} ${String(url).replace('https://x/api/v1/conversations/', '')} ${init?.body ? String(init.body) : ''}`.trim());
      return init?.method === 'DELETE' ? new Response(null, { status: 204 }) : json(200, { id: 'm1', items: [{ id: 'm1' }] });
    }) as unknown as typeof fetch);
    await knockTwice.edit(api, 'c1', 'm1', 'Better');
    await knockTwice.deleteMessage(api, 'c1', 'm1');
    await knockTwice.restore(api, 'c1', 'm1');
    await knockTwice.forward(api, 'c1', 'm1', { targetConversationId: 'c2', clientMessageId: 'k' });
    expect(await knockTwice.message(api, 'c1', 'm1')).toEqual({ id: 'm1' });
    expect(calls).toEqual([
      'PUT c1/messages/m1 {"body":"Better"}',
      'DELETE c1/messages/m1',
      'POST c1/messages/m1/restore',
      'POST c1/messages/m1/forward {"targetConversationId":"c2","clientMessageId":"k"}',
      'GET c1/messages/m1/context?size=0',
    ]);
  });
});
