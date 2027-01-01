import * as Crypto from 'expo-crypto';
import * as SecureStore from 'expo-secure-store';

/**
 * With the push gateway (Phase 126), a notification carries only a number. The phone fetches what it says from its own server, with
 * a secret made here. It is no session: it opens nothing but this phone's own notifications.
 */
export interface PhoneKey {
  server: string;
  key: string;
}

const name = 'ruentis.phonekey';

/** On iPhones, the helper that completes notifications (ios-notice/NoticeService.swift) reads it from the app group, also while the phone is locked. */
const options: SecureStore.SecureStoreOptions = {
  accessGroup: 'group.com.ruentis.app',
  keychainService: 'ruentis-notice',
  keychainAccessible: SecureStore.AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY,
};

export async function readPhoneKey(): Promise<PhoneKey | null> {
  try {
    const saved = JSON.parse((await SecureStore.getItemAsync(name, options)) ?? 'null') as Partial<PhoneKey> | null;
    return typeof saved?.server === 'string' && typeof saved.key === 'string' ? { server: saved.server, key: saved.key } : null;
  } catch {
    return null;
  }
}

/** This phone's secret for a server; made on first use. Undefined when the phone cannot keep it: then the server sends nothing through the gateway. */
export async function phoneKeyFor(server: string): Promise<string | undefined> {
  const saved = await readPhoneKey();
  if (saved?.server === server) return saved.key;
  try {
    const key = Array.from(await Crypto.getRandomBytesAsync(32), (byte) => byte.toString(16).padStart(2, '0')).join('');
    await SecureStore.setItemAsync(name, JSON.stringify({ server, key }), options);
    return key;
  } catch {
    return undefined;
  }
}

export const forgetPhoneKey = (): Promise<void> => SecureStore.deleteItemAsync(name, options).catch(() => undefined);
