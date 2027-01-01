import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import type { ApiClient } from './api/client';
import { ruentis } from './api/ruentis';
import { storeFileName } from './localStore';
import { channelId, setUpActions } from './notificationActions';
import { forgetPhoneKey, phoneKeyFor } from './phoneKey';
import { noticeServer } from './noticeServer';
import { noticeId } from './phoneNotice';
import { servers } from './servers';

/**
 * Push notifications on this phone (Phase 74). The server sends them through Firebase Cloud
 * Messaging (Android) or APNs (iOS) while the app is closed or in the background; the phone
 * registers its token with the server after signing in. A server can use the push gateway instead
 * (Phase 126): then the phone fetches the text with a key of its own (phoneNotice.ts). Tapping a notification opens the
 * conversation, message or thread it is about.
 *
 * - on: registered.
 * - off: switched off on this phone.
 * - denied: the system's notification permission is off for the app.
 * - server: this server does not send to phones of this platform (no credentials set): only while the app is open.
 * - unavailable: this build of the app cannot get a token (Android without google-services.json): only while the app is open.
 */
export type PushState = 'on' | 'off' | 'denied' | 'server' | 'unavailable';

export const devicePlatform: 'android' | 'ios' = Platform.OS === 'ios' ? 'ios' : 'android';

const choiceKey = (server: string, userId: string) => `ruentis.push.${storeFileName(server, userId).replace(/\.json$/, '')}`;

/**
 * While the app is open it shows its own notifications (LiveNotifications.tsx) with a banner and
 * sound. One the server pushed anyway, just before the app was opened, only goes to the list.
 */
export function setUpNotifications(channelName: string): void {
  Notifications.setNotificationHandler({
    handleNotification: async ({ request }) => {
      if (noticeId(request.content.data)) {
        // Android has a task that shows it with its text; iPhones have completed it before.
        return { shouldShowBanner: false, shouldShowList: false, shouldPlaySound: false, shouldSetBadge: false };
      }
      const { data } = request.content;
      // Another server than the open one may push what its closed connection could not say (Phase 128).
      const elsewhere = (await noticeServer(data)) !== servers.current().current;
      const own = !!data?.banner || !!data?.notice || elsewhere;
      return { shouldShowBanner: own, shouldShowList: true, shouldPlaySound: own, shouldSetBadge: false };
    },
  });
  void setUpActions().catch(() => undefined);
  if (Platform.OS === 'android') {
    void Notifications.setNotificationChannelAsync(channelId, {
      name: channelName,
      importance: Notifications.AndroidImportance.HIGH,
      lightColor: '#087e76',
    }).catch(() => undefined);
  }
}

async function token(): Promise<string | null> {
  try {
    const device = await Notifications.getDevicePushTokenAsync();
    return typeof device.data === 'string' && device.data ? device.data : null;
  } catch {
    return null; // no Firebase configuration in this build, or no push support (some emulators)
  }
}

/**
 * Brings this phone's registration up to date after signing in or starting the app: registers it
 * (asking for permission the first time) unless the person switched notifications off here.
 */
export async function syncPush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  const choice = await SecureStore.getItemAsync(choiceKey(server, userId));
  if (choice === 'off') return 'off';
  return enable(api, server, userId, choice === null);
}

/** Switches notifications on for this phone (asks for permission when the system allows it). */
export function enablePush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  return enable(api, server, userId, true);
}

async function enable(api: ApiClient, server: string, userId: string, ask: boolean): Promise<PushState> {
  const { platforms, gatewayServer } = await ruentis.pushConfiguration(api);
  let permission = await Notifications.getPermissionsAsync();
  if (!permission.granted && ask && permission.canAskAgain) permission = await Notifications.requestPermissionsAsync();
  await SecureStore.setItemAsync(choiceKey(server, userId), 'on');
  if (!permission.granted) return 'denied';
  if (!platforms.includes(devicePlatform)) return 'server';
  const value = await token();
  if (!value) return 'unavailable';
  await ruentis.registerDevice(api, devicePlatform, value, await phoneKeyFor(server, gatewayServer));
  return 'on';
}

/** Switches notifications off for this phone; it stays off until switched on again here. */
export async function disablePush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  await SecureStore.setItemAsync(choiceKey(server, userId), 'off');
  await forgetDevice(api, server);
  return 'off';
}

/** Signing out: the server stops pushing to this phone (it would also stop once the session ends). */
export async function forgetDevice(api: ApiClient, server: string): Promise<void> {
  await forgetPhoneKey(server);
  const value = await token();
  if (value) await ruentis.unregisterDevice(api, devicePlatform, value).catch(() => undefined);
}

/** A new token (the services rotate them): registered again when notifications are on. */
export function onTokenChange(api: ApiClient, server: string, userId: string): () => void {
  const subscription = Notifications.addPushTokenListener((next) => {
    if (typeof next.data !== 'string') return;
    void SecureStore.getItemAsync(choiceKey(server, userId)).then((choice) => {
      if (choice === 'off') return;
      void phoneKeyFor(server).then((key) => ruentis.registerDevice(api, devicePlatform, next.data as string, key)).catch(() => undefined);
    });
  });
  return () => subscription.remove();
}

/** Where a notification's web address leads in the app. */
export type PushTarget =
  | { pathname: '/contacts'; params: { tab: 'requests' } }
  | { pathname: '/invitations' }
  | { pathname: '/private/[id]'; params: { id: string } }
  | { pathname: '/support/[id]'; params: { id: string; org?: string } }
  | { pathname: '/conversations/[id]'; params: { id: string; messageId?: string } }
  | { pathname: '/conversations/[id]/thread/[messageId]'; params: { id: string; messageId: string } };

/**
 * The screen for a notification's web app path: `/conversations?id=…` (with `message` and
 * `thread` for reminders), `/support?…&id=…` for support cases,
 * `/contacts?tab=requests` for contact requests. Anything else opens nothing.
 */
export function pushTarget(url: unknown): PushTarget | null {
  if (typeof url !== 'string' || !url.startsWith('/')) return null;
  const [path, query = ''] = url.split('?', 2) as [string, string?];
  const params = new Map<string, string>();
  for (const pair of query.split('&')) {
    const [key, value = ''] = pair.split('=', 2) as [string, string?];
    if (key) params.set(decodeURIComponent(key), decodeURIComponent(value));
  }
  if (path === '/contacts' && params.get('tab') === 'requests') return { pathname: '/contacts', params: { tab: 'requests' } };
  if ((path === '/organizations' || path === '/channels') && params.get('show') === 'invitations') return { pathname: '/invitations' };
  const id = params.get('id');
  if (path === '/private' && id) return { pathname: '/private/[id]', params: { id } };
  if (!id || (path !== '/conversations' && path !== '/support')) return null;
  if (path === '/support') {
    const org = params.get('org');
    return { pathname: '/support/[id]', params: org ? { id, org } : { id } };
  }
  const thread = params.get('thread');
  if (thread) return { pathname: '/conversations/[id]/thread/[messageId]', params: { id, messageId: thread } };
  const message = params.get('message');
  return { pathname: '/conversations/[id]', params: message ? { id, messageId: message } : { id } };
}

/** A quiet-hours time as typed ("7:30", "22", "0730") in the HH:mm form the server keeps, or null. */
export function quietTime(text: string): string | null {
  const value = text.trim();
  const match = /^(\d{1,2})(?:[:.h]?(\d{2}))?$/.exec(value);
  if (!match) return null;
  const hours = Number(match[1]);
  const minutes = match[2] === undefined ? 0 : Number(match[2]);
  if (hours > 23 || minutes > 59) return null;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

/** The phone's IANA time zone, saved with quiet hours so they follow the person's clock. */
export function phoneTimeZone(): string | null {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}
