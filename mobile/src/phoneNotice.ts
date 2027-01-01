import type { PhoneNotificationResponse } from '@contracts';
import * as Notifications from 'expo-notifications';
import { userAgent } from './api/client';
import { t } from './i18n';
import { channelId, messageCategory } from './notificationActions';
import { readPhoneKey } from './phoneKey';

/** A notification from the push gateway: only the number of the server there, and its own. */
export function noticeId(data: unknown): string | null {
  if (!data || typeof data !== 'object') return null;
  const { server, id } = data as Record<string, unknown>;
  return typeof server === 'string' && typeof id === 'string' && /^[\w-]{8,64}$/.test(id) ? id : null;
}

const unknownNotice = 'ruentis-new';

type Fetched = PhoneNotificationResponse | 'nothing' | 'unreachable';

async function fetchNotice(id: string, attempts: number, pauseMs: number): Promise<Fetched> {
  const saved = await readPhoneKey();
  if (!saved) return 'nothing'; // signed out, or switched off on this phone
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
        if (typeof notice.title === 'string' && typeof notice.body === 'string' && typeof notice.tag === 'string') return notice as PhoneNotificationResponse;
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
export async function showNotice(id: string, attempts = 2, pauseMs = 2000): Promise<void> {
  const notice = await fetchNotice(id, attempts, pauseMs);
  if (notice === 'nothing') return;
  if (notice === 'unreachable') {
    await Notifications.scheduleNotificationAsync({ identifier: unknownNotice, content: { title: 'Ruentis', body: t.newMessage }, trigger: { channelId } });
    return;
  }
  const { title, body, url, tag, conversationId, sequence, threadRootId, unread } = notice;
  if (sequence) {
    if ((newest.get(tag) ?? 0) > sequence) return;
    newest.set(tag, sequence);
  }
  await Notifications.scheduleNotificationAsync({
    identifier: tag,
    content: {
      title,
      body,
      data: { url, tag, ...(conversationId && sequence ? { conversationId, sequence, ...(threadRootId ? { threadRootId } : {}) } : {}) },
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
