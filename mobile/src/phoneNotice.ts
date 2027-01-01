import type { PhoneNotificationResponse } from '@contracts';
import * as Notifications from 'expo-notifications';
import { userAgent } from './api/client';
import { t } from './i18n';
import { channelId, messageCategory } from './notificationActions';
import { gatewayNumber, serverLine } from './noticeServer';
import { readPhoneKeys, type PhoneKey } from './phoneKey';

/** A notification from the push gateway: only the number of the server there, and its own. */
export function noticeId(data: unknown): string | null {
  if (!data || typeof data !== 'object') return null;
  const { server, id } = data as Record<string, unknown>;
  return typeof server === 'string' && typeof id === 'string' && /^[\w-]{8,64}$/.test(id) ? id : null;
}

const unknownNotice = 'ruentis-new';

type Fetched = { server: string; notice: PhoneNotificationResponse } | 'nothing' | 'unreachable';

/**
 * Asks the server the notification names. While the phone does not know that number, it asks each of its servers with
 * the secret it has for that one (Phase 128): only the right one has an answer.
 */
async function fetchNotice(id: string, number: string | null, attempts: number, pauseMs: number): Promise<Fetched> {
  const keys = await readPhoneKeys();
  const named = keys.filter((k) => number && k.gateway === number);
  const asked = named.length > 0 ? named : keys;
  return new Promise((resolve) => {
    let left = asked.length;
    let none: Fetched = 'nothing';
    if (left === 0) resolve(none); // signed out, or switched off on this phone
    for (const key of asked) {
      void fetchFrom(key, id, attempts, pauseMs).then((answer) => {
        if (typeof answer === 'object') resolve(answer);
        if (answer === 'unreachable') none = answer;
        if (--left === 0) resolve(none);
      });
    }
  });
}

async function fetchFrom(saved: PhoneKey, id: string, attempts: number, pauseMs: number): Promise<Fetched> {
  for (let attempt = 1; ; attempt++) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 8000);
    try {
      const response = await fetch(`${saved.server}/api/v1/notifications/phone/${id}`, {
        headers: { Accept: 'application/json', 'Cache-Control': 'no-store', 'User-Agent': userAgent, 'X-Ruentis-Phone-Key': saved.key },
        credentials: 'omit',
        signal: controller.signal,
      });
      // The message was deleted, or the sign-in ended: there is nothing to tell.
      if (response.status === 404) return 'nothing';
      if (response.ok) {
        const notice = (await response.json()) as Partial<PhoneNotificationResponse>;
        if (typeof notice.title === 'string' && typeof notice.body === 'string' && typeof notice.tag === 'string') return { server: saved.server, notice: notice as PhoneNotificationResponse };
      }
    } catch {
      // No connection, or the answer of something else, such as a Wi-Fi sign-in page.
    } finally {
      clearTimeout(timer);
    }
    if (attempt >= attempts) return 'unreachable';
    await new Promise((resolve) => setTimeout(resolve, pauseMs));
  }
}

/** The newest message shown for each conversation: answers can arrive in another order. */
const newest = new Map<string, number>();

/** Android: completes a notification from the gateway and shows it. "New message" when the server cannot be reached. */
export async function showNotice(data: unknown, attempts = 2, pauseMs = 2000): Promise<void> {
  const id = noticeId(data);
  if (!id) return;
  const number = gatewayNumber(data);
  const fetched = await fetchNotice(id, number, attempts, pauseMs);
  if (fetched === 'nothing') return;
  if (fetched === 'unreachable') {
    const server = (await readPhoneKeys()).find((k) => number && k.gateway === number)?.server;
    const content = { title: 'Ruentis', body: t.newMessage, ...(server ? { ...serverLine(server), data: { address: server } } : {}) };
    await Notifications.scheduleNotificationAsync({ identifier: unknownNotice, content, trigger: { channelId } });
    return;
  }
  const { server, notice } = fetched;
  const { title, body, url, tag, conversationId, sequence, threadRootId, unread } = notice;
  if (sequence) {
    const key = `${server}|${tag}`;
    if ((newest.get(key) ?? 0) > sequence) return;
    newest.set(key, sequence);
  }
  await Notifications.scheduleNotificationAsync({
    identifier: tag,
    content: {
      title,
      ...serverLine(server),
      body,
      data: { address: server, url, tag, ...(conversationId && sequence ? { conversationId, sequence, ...(threadRootId ? { threadRootId } : {}) } : {}) },
      ...(conversationId ? { categoryIdentifier: messageCategory, badge: Math.max(1, unread ?? 1) } : {}),
    },
    trigger: { channelId },
  });
}

/** The app is open, so "New message" has said what it could: it leaves the phone's list. */
export async function clearUnknownNotices(): Promise<void> {
  for (const { request } of await Notifications.getPresentedNotificationsAsync()) {
    if (request.identifier === unknownNotice || noticeId(request.content.data)) await Notifications.dismissNotificationAsync(request.identifier);
  }
}
