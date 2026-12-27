import type { ConversationEntryResponse } from '@contracts';
import type { ApiClient } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { canReport, isHidden, withoutQuote } from '../blocking';
import { blockText, describeEntry, reportReason, reportText } from '../i18n';

const ben = { id: 'ben', displayName: 'Ben', avatar: { initials: 'B' } };
const blocked = new Set(['ben']);

describe('blocking and reporting (Phase 131)', () => {
  it('hides a blocked person in groups and channels, not in direct or website conversations', () => {
    expect(isHidden(blocked, 'group', ben)).toBe(true);
    expect(isHidden(blocked, 'channel', ben)).toBe(true);
    expect(isHidden(blocked, 'direct', ben)).toBe(false);
    expect(isHidden(blocked, 'website', ben)).toBe(false);
    expect(isHidden(blocked, undefined, ben)).toBe(false);
    expect(isHidden(blocked, 'group', { id: 'ana' })).toBe(false);
    expect(isHidden(blocked, 'group', null)).toBe(false);
  });

  it('offers reporting for messages of other people that are still there', () => {
    const entry = { actor: ben, deletedAtUtc: null };
    expect(canReport(entry, 'direct', 'ana')).toBe(true);
    expect(canReport(entry, 'group', 'ben')).toBe(false);
    expect(canReport(entry, 'website', 'ana')).toBe(false);
    expect(canReport(entry, undefined, 'ana')).toBe(false);
    expect(canReport({ actor: ben, deletedAtUtc: '2026-12-27T10:00:00Z' }, 'group', 'ana')).toBe(false);
    expect(canReport({ actor: null, deletedAtUtc: null }, 'group', 'ana')).toBe(false);
  });

  it('keeps the words of a blocked person out of event lines', () => {
    const pinned = { kind: 'pinned', actor: { ...ben, id: 'ana', displayName: 'Ana' }, subject: null, text: null, replyTo: { id: 'm1', author: ben, excerpt: 'Rude words', deleted: false } } as unknown as ConversationEntryResponse;
    const hidden = withoutQuote(pinned, (author) => isHidden(blocked, 'group', author), 'hidden');
    expect(describeEntry(hidden, 'group', 'en')).toBe('Ana pinned a message: hidden');
    expect(withoutQuote(pinned, () => false, 'hidden')).toBe(pinned);
  });

  it("uses the web app's texts in both languages", () => {
    expect(reportText('toOrganization', { organization: 'Acme' }, 'en')).toBe('The owners and administrators of Acme review it.');
    expect(reportText('personTitle', { name: 'Ben' }, 'es')).toBe('Denunciar a Ben');
    expect(reportReason('hate', 'es')).toBe('Odio o discriminación');
    expect(blockText('title', { name: 'Ben' }, 'en')).toBe('Block Ben?');
  });

  it('calls the server', async () => {
    const calls: unknown[] = [];
    const api = {
      get: async (path: string) => (calls.push(['GET', path]), [{ user: ben, sinceUtc: '2026-12-27T10:00:00Z' }]),
      send: async (method: string, path: string, body?: unknown) => void calls.push(body === undefined ? [method, path] : [method, path, body]),
    } as unknown as ApiClient;
    const report = { conversationId: 'c1', messageId: 'm1', userId: 'ben', reason: 'spam' as const, comment: null };
    expect((await knockTwice.blockedPeople(api)).map((b) => b.user.id)).toEqual(['ben']);
    await knockTwice.block(api, 'ben');
    await knockTwice.unblock(api, 'ben');
    await knockTwice.report(api, report);
    expect(calls).toEqual([
      ['GET', '/api/v1/contacts/blocked'],
      ['POST', '/api/v1/contacts/ben/block'],
      ['DELETE', '/api/v1/contacts/ben/block'],
      ['POST', '/api/v1/reports', report],
    ]);
  });
});
