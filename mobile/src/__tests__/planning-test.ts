import type { ConversationEntryResponse } from '@contracts';
import { HubConnectionState } from '@microsoft/signalr';
import { presetTimes } from '@shared/planningTimes';
import { dueReminders } from '../activity';
import { ApiClient } from '../api/client';
import { knockTwice, type ReminderResponse } from '../api/knockTwice';
import { at } from '../chat/TimeSheet';
import { failureText, fileCount } from '../i18n';
import { Realtime, type HubLike } from '../realtime/realtime';
import { upsertEntry } from '../timeline';

jest.mock('expo-secure-store', () => ({}));
jest.mock('@react-native-community/datetimepicker', () => ({ __esModule: true, default: () => null, DateTimePickerAndroid: { open: jest.fn() } }));

const entry = (extra: Partial<ConversationEntryResponse>) => ({ id: 'm1', sequence: 1, version: 1, body: 'Hi', ...extra }) as ConversationEntryResponse;

describe('saved, scheduled and reminders (Phase 145)', () => {
  it('keeps a message saved when a live event does not say so', () => {
    const list = [entry({ saved: true })];
    expect(upsertEntry(list, entry({ version: 2, body: 'Edited' }))[0]).toMatchObject({ body: 'Edited', saved: true });
    expect(upsertEntry(list, entry({ version: 2, saved: false }))[0]!.saved).toBe(false);
  });

  it('counts only reminders whose time came', () => {
    const all = [{ id: 'a', status: 'due' }, { id: 'b', status: 'pending' }] as ReminderResponse[];
    expect(dueReminders(all).map((r) => r.id)).toEqual(['a']);
  });

  it('offers the quick times of the web app, and joins a chosen day and time', () => {
    const monday = new Date(2026, 11, 28, 15, 30);
    const times = Object.fromEntries(presetTimes(monday).map((x) => [x.key, x.at]));
    expect(times.in20).toEqual(new Date(2026, 11, 28, 15, 50));
    expect(times.tomorrow).toEqual(new Date(2026, 11, 29, 9, 0));
    expect(times.monday).toEqual(new Date(2027, 0, 4, 9, 0)); // the next one, not today
    expect(at(new Date(2027, 1, 3, 8, 0), new Date(2026, 0, 1, 17, 45, 12))).toEqual(new Date(2027, 1, 3, 17, 45));
  });

  it('says why a message did not go out', () => {
    expect(failureText('scheduled_not_pending')).not.toBe(failureText(null));
    expect(failureText('something_new')).toBe(failureText(null));
    expect(failureText(null)).not.toContain('{{');
    expect([fileCount(1), fileCount(2)]).toEqual(['1 file', '2 files']);
  });

  it('asks the server the way its API says', async () => {
    const calls: [string, string, unknown][] = [];
    const api = {
      get: async (path: string) => void calls.push(['GET', path, undefined]),
      send: async (method: string, path: string, body?: unknown) => void calls.push([method, path, body]),
    } as unknown as ApiClient;
    const message = { body: 'Later', replyToId: null, attachmentIds: ['f1'], mentionUserIds: [], threadRootId: 'r1', alsoInConversation: true, sendAtUtc: '2026-12-29T09:00:00Z' };
    await knockTwice.setSaved(api, 'c1', 'm1', true);
    await knockTwice.schedule(api, 'c1', message);
    await knockTwice.changeScheduled(api, 's1', 'New', '2026-12-30T09:00:00Z');
    await knockTwice.removeScheduled(api, 's1');
    await knockTwice.remind(api, 'c1', 'm1', '2026-12-29T09:00:00Z');
    await knockTwice.removeReminder(api, 'r1');
    expect(await knockTwice.scheduled(api)).toEqual([]);
    expect((await knockTwice.saved(api, 'a b')).items).toEqual([]);
    expect(calls).toEqual([
      ['PUT', '/api/v1/conversations/c1/messages/m1/saved', { saved: true }],
      ['POST', '/api/v1/conversations/c1/scheduled', message],
      ['PUT', '/api/v1/scheduled/s1', { body: 'New', sendAtUtc: '2026-12-30T09:00:00Z' }],
      ['DELETE', '/api/v1/scheduled/s1', undefined],
      ['POST', '/api/v1/conversations/c1/messages/m1/reminder', { remindAtUtc: '2026-12-29T09:00:00Z' }],
      ['DELETE', '/api/v1/reminders/r1', undefined],
      ['GET', '/api/v1/scheduled', undefined],
      ['GET', '/api/v1/saved?before=a%20b', undefined],
    ]);
  });

  it('hears of changes made on other devices', () => {
    const handlers = new Map<string, (event: unknown) => void>();
    const hub = {
      state: HubConnectionState.Disconnected,
      on: (name: string, handler: (event: unknown) => void) => void handlers.set(name, handler),
      onreconnecting: () => undefined,
      onreconnected: () => undefined,
      onclose: () => undefined,
      start: async () => undefined,
      stop: async () => undefined,
      invoke: async () => undefined,
    } as unknown as HubLike;
    const realtime = new Realtime('https://chat.example.com', () => hub);
    const kinds: string[] = [];
    const off = realtime.onPlanning((event) => kinds.push(event.kind));
    void realtime.start();
    handlers.get('PlanningChanged')!({ kind: 'scheduled' });
    off();
    handlers.get('PlanningChanged')!({ kind: 'reminders' });
    expect(kinds).toEqual(['scheduled']);
  });
});
