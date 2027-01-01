import { useSyncExternalStore } from 'react';
import { router } from 'expo-router';
import { pushTarget, type PushTarget } from './push';
import { isOpenLink, offeredPlace, offeredServer } from './serverLink';
import { isSignedIn, servers } from './servers';

/**
 * What a link to a page of a server opens in the app (Phase 129): a chat, message, thread or support case, or the
 * invitations. Anybody can write such a link, so it only leads somewhere; private chats, where opening is already an
 * answer, are not among them. Null: nothing the app has a screen for.
 */
export function linkTarget(place: string | null | undefined): PushTarget | null {
  if (!place) return null;
  try {
    const target = pushTarget(place.split('#', 1)[0]);
    if (!target || target.pathname === '/private/[id]') return null;
    return Object.values('params' in target ? target.params : {}).every((v) => v === 'requests' || /^[0-9a-f-]{36}$/i.test(v)) ? target : null;
  } catch {
    return null; // not a well-formed address
  }
}

/** What is to be opened, and where. It waits until its server is open and somebody is signed in there (LiveNotifications). */
export interface Opening {
  server: string;
  target: PushTarget | null;
  /** Its server has been shown: switching away from it gives up. */
  shown?: boolean;
}

let opening: Opening | null = null;
const listeners = new Set<() => void>();
const current = () => opening;
const subscribe = (listener: () => void) => {
  listeners.add(listener);
  return () => void listeners.delete(listener);
};

export function setOpening(next: Opening | null): void {
  opening = next;
  listeners.forEach((listener) => listener());
}

export const useOpening = (): Opening | null => useSyncExternalStore(subscribe, current);

/** The page of one of the phone's servers that a web address leads to, when the app can show it. */
export function placeHere(href: string): Opening | null {
  const parts = /^(https?:\/\/[^/?#]+)(.*)$/i.exec(href);
  if (!parts) return null;
  const address = parts[1]!.toLowerCase() + parts[2]!;
  // A server may live below a path of its address, so the longest one counts.
  const server = servers
    .current()
    .servers.filter((s) => isSignedIn(s) && address.startsWith(`${s.address}/`))
    .sort((a, b) => b.address.length - a.address.length)[0];
  const target = server ? linkTarget(address.slice(server.address.length)) : null;
  return server && target ? { server: server.address, target } : null;
}

/** A link tapped in a chat: true when the app opens it itself instead of the browser. */
export function openInside(href: string): boolean {
  if (isOpenLink(href)) {
    const server = offeredServer(href);
    if (!server) return false;
    const to = linkTarget(offeredPlace(href)) ? offeredPlace(href)! : undefined;
    router.push({ pathname: '/connect', params: { server, ...(to ? { to } : {}) } });
    return true;
  }
  const place = placeHere(href);
  if (place) setOpening(place);
  return !!place;
}
