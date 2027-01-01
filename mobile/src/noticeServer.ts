import * as Notifications from 'expo-notifications';
import { readPhoneKeys, type PhoneKey } from './phoneKey';
import { shownServer } from './serverLink';
import { servers } from './servers';

/** From the push gateway: the number of the person's server there. */
export function gatewayNumber(data: unknown): string | null {
  if (!data || typeof data !== 'object') return null;
  const { server, id } = data as Record<string, unknown>;
  return typeof server === 'string' && typeof id === 'string' ? server : null;
}

/**
 * Which server a notification is from (Phase 128). The app and the iPhone's helper write its address into those they
 * complete. A server that sends by itself names the secret this phone has for it. Undefined: it does not say, because
 * the server is older. Null: the phone has forgotten that secret, for example after signing out.
 */
export function serverOf(data: unknown, keys: readonly PhoneKey[]): string | null | undefined {
  if (!data || typeof data !== 'object') return undefined;
  const { address, source } = data as Record<string, unknown>;
  if (typeof address === 'string') return address;
  if (typeof source === 'string') return keys.find((k) => k.source === source)?.server ?? null;
  const number = gatewayNumber(data);
  return number ? keys.find((k) => k.gateway === number)?.server : undefined;
}

/** The same, for acting on it: one that does not say counts as the open server's. */
export function actingServer(data: unknown, keys: readonly PhoneKey[]): string | null {
  const from = serverOf(data, keys);
  const { current, servers: all } = servers.current();
  return from === undefined || (from === null && all.length === 1) ? current : from;
}

export const noticeServer = async (data: unknown): Promise<string | null> => actingServer(data, await readPhoneKeys());

/** Under which server a notification stands, when there are several. */
export const serverLine = (server: string): { subtitle?: string } => (servers.current().servers.length > 1 ? { subtitle: shownServer(server) } : {});

/** Takes away those of a server's notifications that `done` names. */
export async function dismissNotices(server: string, done: (data: unknown) => boolean): Promise<void> {
  try {
    const presented = await Notifications.getPresentedNotificationsAsync();
    if (presented.length === 0) return;
    const keys = await readPhoneKeys();
    for (const { request } of presented) {
      const { data } = request.content;
      if (actingServer(data, keys) === server && done(data)) await Notifications.dismissNotificationAsync(request.identifier);
    }
  } catch {
    // They stay until the person takes them away.
  }
}
