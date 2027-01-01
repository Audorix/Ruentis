import { normalizeServerAddress } from './api/serverAddress';

/**
 * Links that bring a server's address along (Phase 127), from the QR code or the button on a
 * server's "Get the app" page: https://ruentis.app/open/en#server=https%3A%2F%2Fchat.example.com, and
 * the same with ruentis://open from the page on ruentis.app. The address is only an offer: anybody can
 * make such a link, so the app connects to nothing before the person confirms it (app/connect.tsx).
 * Since Phase 129 a link can also name a page of that server: …&to=%2Fconversations%3Fid%3D… (linkTarget.ts).
 */
const openLink = /^(?:https:\/\/ruentis\.app\/open|ruentis:\/\/open)(?:\/[^?#]*)?(?:\?[^#]*)?(?:#(.*))?$/i;

/** Whether the link asks to open the app; what it offers is read separately. */
export const isOpenLink = (link: string): boolean => openLink.test(link);

function part(link: string, name: string): string | null {
  const found = openLink.exec(link)?.[1]?.split('&').find((p) => p.startsWith(`${name}=`));
  try {
    return found ? decodeURIComponent(found.slice(name.length + 1)) : null;
  } catch {
    return null;
  }
}

/** The server a link offers, or null when it has none that can be used. */
export function offeredServer(link: string): string | null {
  const server = part(link, 'server');
  return server ? usableServer(server) : null;
}

/** The page of that server it leads to, as written: what the app can open of it is for linkTarget.ts to say. */
export const offeredPlace = (link: string): string | null => part(link, 'to');

/**
 * Browsers write a domain with other letters as xn--…, and so do real links. An address with the
 * letters themselves could pass for another one (a Cyrillic "а"), so it is not taken.
 */
export function usableServer(address: string): string | null {
  return /^[\x21-\x7e]+$/.test(address) ? normalizeServerAddress(address) : null;
}

/** As people know it: without https://. An unprotected http:// stays visible. */
export const shownServer = (address: string): string => address.replace(/^https:\/\//, '');
