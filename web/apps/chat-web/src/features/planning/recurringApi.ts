import type { Weekday } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 174 (ADR-075): messages that repeat. */

export interface RecurrenceSchedule {
  frequency: 'daily' | 'weekly' | 'monthly';
  weekdays: Weekday[] | null;
  dayOfMonth: number | null;
  /** "09:00", in `timeZone`. */
  time: string;
  timeZone: string;
}

export interface RecurringRun {
  dueAtUtc: string;
  finishedAtUtc: string;
  outcome: 'done' | 'failed' | 'skipped';
  code: string | null;
}

export interface RecurringMessage {
  id: string;
  conversationId: string;
  conversationType: string | null;
  conversationTitle: string | null;
  body: string;
  schedule: RecurrenceSchedule;
  status: 'active' | 'paused';
  /** Set when the server paused it. */
  pauseCode: string | null;
  nextRunAtUtc: string | null;
  lastRun: RecurringRun | null;
}

const one = (id: string) => `/api/v1/recurring/${encodeURIComponent(id)}`;

export const createRecurring = (conversationId: string, message: { body: string; schedule: RecurrenceSchedule; mentionUserIds: string[] }) =>
  sendJson<RecurringMessage>('POST', `/api/v1/conversations/${encodeURIComponent(conversationId)}/recurring`, message);
export const listRecurring = async () => (await getJson<RecurringMessage[]>('/api/v1/recurring')).body ?? [];
export const updateRecurring = (id: string, body: string, schedule: RecurrenceSchedule) => sendJson<RecurringMessage>('PUT', one(id), { body, schedule });
export const pauseRecurring = (id: string) => sendJson<RecurringMessage>('POST', `${one(id)}/pause`);
export const resumeRecurring = (id: string) => sendJson<RecurringMessage>('POST', `${one(id)}/resume`);
export const deleteRecurring = (id: string) => sendJson('DELETE', one(id));
export const listRecurringRuns = async (id: string) => (await getJson<RecurringRun[]>(`${one(id)}/runs`)).body ?? [];
