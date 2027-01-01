import { normalizeServerAddress } from './api/serverAddress';

/**
 * Links that bring a server's address along (Phase 127), from the QR code or the button on a
 * server's "Get the app" page: https://ruentis.app/open/en#server=https%3A%2F%2Fchat.example.com, and
 * the same with ruentis://open from the page on ruentis.app. The address is only an offer: anybody can
 * make such a link, so the app connects to nothing before the person confirms it (app/connect.tsx).
 */
const openLink = /^(?:https:\/\/ruentis\.app\/open|ruentis:\/\/open)(?:\/[^?#]*)?(?:\?[^#]*)?(?:#(.*))?$/i;

/** Whether the link asks to open the app; what it offers is read separately. */
export const isOpenLink = (link: string): boolean => openLink.test(link);

/** The server a link offers, or null when it has none that can be used. */
export function offeredServer(link: string): string | null {
  const part = openLink.exec(link)?.[1]?.split('&').find((p) => p.startsWith('server='));
  if (!part) return null;
  try {
    return usableServer(decodeURIComponent(part.slice('server='.length)));
  } catch {
    return null;
  }
}

/**
 * Browsers write a domain with other letters as xn--…, and so do real links. An address with the
 * letters themselves could pass for another one (a Cyrillic "а"), so it is not taken.
 */
export function usableServer(address: string): string | null {
  return /^[\x21-\x7e]+$/.test(address) ? normalizeServerAddress(address) : null;
}

/** As people know it: without https://. An unprotected http:// stays visible. */
export const shownServer = (address: string): string => address.replace(/^https:\/\//, '');
