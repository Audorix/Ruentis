import * as Crypto from 'expo-crypto';
import * as SecureStore from 'expo-secure-store';

/**
 * With the push gateway (Phase 126), a notification carries only a number. The phone fetches what it says from its own server, with
 * a secret made here, another one for each server (Phase 128). It is no session: it opens nothing but this phone's own notifications.
 */
export interface PhoneKey {
  server: string;
  key: string;
  /** The server's number at the gateway, which its notifications carry; null while it is not known. */
  gateway: string | null;
  /** The start of the secret's hash: a server that sends by itself names it in its notifications. */
  source: string;
}

const name = 'ruentis.phonekey';

/** On iPhones, the helper that completes notifications (ios-notice/NoticeService.swift) reads it from the app group, also while the phone is locked. */
const options: SecureStore.SecureStoreOptions = {
  accessGroup: 'group.com.ruentis.app',
  keychainService: 'ruentis-notice',
  keychainAccessible: SecureStore.AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY,
};

export async function readPhoneKeys(): Promise<PhoneKey[]> {
  try {
    const saved = JSON.parse((await SecureStore.getItemAsync(name, options)) ?? '[]') as Partial<PhoneKey>[];
    return Array.isArray(saved) ? saved.filter((k): k is PhoneKey => typeof k?.server === 'string' && typeof k.key === 'string' && typeof k.source === 'string') : [];
  } catch {
    return [];
  }
}

let last: Promise<unknown> = Promise.resolve();

/** One change at a time: several servers may register at once. */
function change<T>(make: (keys: PhoneKey[]) => Promise<T>): Promise<T> {
  const next = last.then(async () => make(await readPhoneKeys()));
  last = next.catch(() => undefined);
  return next;
}

const save = (keys: readonly PhoneKey[]) => SecureStore.setItemAsync(name, JSON.stringify(keys), options);

/** This phone's secret for a server; made on first use. Undefined when the phone cannot keep it: then the server sends nothing through the gateway. */
export function phoneKeyFor(server: string, gateway: string | null = null): Promise<string | undefined> {
  return change(async (keys) => {
    const saved = keys.find((k) => k.server === server);
    try {
      if (saved) {
        if (gateway && saved.gateway !== gateway) await save(keys.map((k) => (k === saved ? { ...k, gateway } : k)));
        return saved.key;
      }
      const key = Array.from(await Crypto.getRandomBytesAsync(32), (byte) => byte.toString(16).padStart(2, '0')).join('');
      const source = (await Crypto.digestStringAsync(Crypto.CryptoDigestAlgorithm.SHA256, key)).slice(0, 16);
      await save([...keys, { server, key, gateway, source }]);
      return key;
    } catch {
      return saved?.key;
    }
  });
}

export function forgetPhoneKey(server: string): Promise<void> {
  return change(async (keys) => {
    const left = keys.filter((k) => k.server !== server);
    await (left.length > 0 ? save(left) : SecureStore.deleteItemAsync(name, options));
  }).catch(() => undefined);
}
