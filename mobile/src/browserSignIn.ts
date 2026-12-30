import * as Crypto from 'expo-crypto';
import * as SecureStore from 'expo-secure-store';
import * as WebBrowser from 'expo-web-browser';
import type { AuthConfigurationResponse, CurrentUserResponse } from '@contracts';
import { ApiError, type ApiClient } from './api/client';
import { ruentis } from './api/ruentis';

/**
 * Signing in through the phone's browser (Phase 134): Google, Microsoft, Apple or an organization's
 * own sign-in, and passkeys. The app keeps a secret and sends only its SHA-256 along. The browser comes back with
 * a code that is worth something only together with that secret.
 */

/** Where the browser comes back to after a sign-in; the server knows the same address. */
export const returnAddress = 'ruentis://signed-in';
/** Where the server's pages for a new account and a forgotten password lead back to. */
export const appAddress = 'ruentis://sign-in';

const pendingKey = 'ruentis.browserSignIn';
/** Longer than anyone needs to sign in; an older start is forgotten. */
const pendingMs = 30 * 60 * 1000;

export type BrowserProvider = AuthConfigurationResponse['externalProviders'][number];

interface Pending {
  server: string;
  secret: string;
  startedAt: number;
}

/**
 * The buttons to offer. Apple requires a sign-in as private as its own beside Google's and
 * Microsoft's (App Review 4.8): on iPhones and iPads those need a server that offers Apple's too.
 */
export function browserProviders(config: AuthConfigurationResponse | null, platform: string): BrowserProvider[] {
  if (!config?.appSignIn) return [];
  const offered = config.externalProviders;
  if (platform !== 'ios') return [...offered];
  return offered.includes('apple') ? ['apple', ...offered.filter((p) => p !== 'apple')] : [];
}

/**
 * Passkeys belong to the server's domain, not to the app, which works with many servers: its own page
 * in the phone's browser asks for them (Phase 158).
 */
export const passkeyPath = '/api/v1/auth/passkey/app';
export const offersPasskeys = (config: AuthConfigurationResponse | null): boolean => !!config?.appSignIn && !!config.passkeyDomain;

/** The part after the @, or null when this is not an email address. */
export function emailDomain(email: string): string | null {
  const match = /^[^\s@]+@([^\s@]+\.[^\s@]+)$/.exec(email.trim());
  return match ? match[1]!.toLowerCase() : null;
}

/** One value from the address the browser came back with (`URL` treats own schemes differently per platform). */
export function returnValue(address: string, name: 'code' | 'error'): string | null {
  if (!address.startsWith(`${returnAddress}?`)) return null;
  for (const part of address.slice(returnAddress.length + 1).split('#')[0]!.split('&')) {
    const [key, value] = part.split('=');
    if (key !== name || !value) continue;
    try {
      return decodeURIComponent(value);
    } catch {
      return null;
    }
  }
  return null;
}

const base64Url = (text: string) => text.replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

/** The last address the browser came back with, and what became of it. */
let last: { address: string; result: Promise<CurrentUserResponse | null> } | null = null;

/** Opens the browser. The address it came back with, or null when it was closed before. */
export async function openSignIn(api: ApiClient, path: string): Promise<string | null> {
  const secret = [...Crypto.getRandomBytes(32)].map((byte) => byte.toString(16).padStart(2, '0')).join('');
  const challenge = base64Url(
    await Crypto.digestStringAsync(Crypto.CryptoDigestAlgorithm.SHA256, secret, { encoding: Crypto.CryptoEncoding.BASE64 }),
  );
  last = null;
  // Kept safe on the phone: the system may close the app while the browser is in front.
  const pending: Pending = { server: api.baseUrl, secret, startedAt: Date.now() };
  await SecureStore.setItemAsync(pendingKey, JSON.stringify(pending));
  const result = await WebBrowser.openAuthSessionAsync(api.url(`${path}?app=${challenge}`), returnAddress);
  return result.type === 'success' ? result.url : null;
}

/** The server's own page (new account, forgotten password), with a way back to the app. */
export async function openServerPage(api: ApiClient, path: '/register' | '/forgot-password'): Promise<void> {
  await WebBrowser.openAuthSessionAsync(api.url(`${path}?app=1`), appAddress, { preferEphemeralSession: true });
}

/**
 * Finishes the sign-in the browser came back from. The same address may arrive twice (from the
 * browser and as a link that opens the app): both get the one result. Null for an address that
 * belongs to no sign-in started here, which any app or page could have opened.
 */
export function finishSignIn(api: ApiClient, address: string): Promise<CurrentUserResponse | null> {
  if (last?.address !== address) last = { address, result: exchange(api, address) };
  return last.result;
}

async function exchange(api: ApiClient, address: string): Promise<CurrentUserResponse | null> {
  const code = returnValue(address, 'code');
  const error = returnValue(address, 'error');
  if (!code && !error) return null;
  const pending = await takePending();
  if (!pending || pending.server !== api.baseUrl) return null;
  if (!code) throw new ApiError('http', { code: error! });
  return ruentis.completeAppSignIn(api, code, pending.secret);
}

async function takePending(): Promise<Pending | null> {
  const text = await SecureStore.getItemAsync(pendingKey).catch(() => null);
  if (!text) return null;
  await SecureStore.deleteItemAsync(pendingKey);
  try {
    const pending = JSON.parse(text) as Pending;
    return Date.now() - pending.startedAt < pendingMs ? pending : null;
  } catch {
    return null;
  }
}

// Links that open the app (app/+native-intent.ts).
let waiting: string | null = null;
let listener: ((address: string) => void) | null = null;

/** The browser opened the app with this address. Before the session is ready it is kept for `takeArrived`. */
export function arrive(address: string): void {
  if (listener) listener(address);
  else waiting = address;
}

export function takeArrived(): string | null {
  const address = waiting;
  waiting = null;
  return address;
}

export function onArrived(next: (address: string) => void): () => void {
  listener = next;
  return () => {
    if (listener === next) listener = null;
  };
}
