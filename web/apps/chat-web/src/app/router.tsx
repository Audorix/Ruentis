import { useSyncExternalStore, type AnchorHTMLAttributes, type MouseEvent } from 'react';

/**
 * Minimal history-based router for the handful of Phase 2 routes. Avoids a routing dependency
 * until the chat application (Phase 8) needs nested routes and data loading.
 */

const listeners = new Set<() => void>();
const snapshot = () => window.location.pathname + window.location.search;

/** Asked before leaving for another address: null lets it happen, a promise decides (unsaved changes). */
export type NavigationGuard = (to: string) => Promise<boolean> | null;
let guard: NavigationGuard | null = null;
let guardedAddress = '';

/** One guard at a time; replacing the address (sign-out, corrections) is never asked about. */
export function setNavigationGuard(next: NavigationGuard | null): void {
  guard = next;
  guardedAddress = snapshot();
}

const notify = () => {
  guardedAddress = snapshot();
  listeners.forEach((listener) => listener());
};

/** Runs <paramref name="go"/> now, or once the guard agrees. True when it waits for an answer. */
function ask(to: string, go: () => void): boolean {
  const answer = guard?.(to);
  if (!answer) return false;
  void answer.then((ok) => {
    if (!ok) return;
    guard = null;
    go();
  });
  return true;
}

// Back and forward have already changed the address when they are reported: it is put back while asking.
function onPopState(): void {
  const to = snapshot();
  const from = guardedAddress;
  if (guard && to !== from && ask(to, () => navigate(to))) window.history.pushState(null, '', from);
  else notify();
}

function subscribe(listener: () => void): () => void {
  if (listeners.size === 0) window.addEventListener('popstate', onPopState);
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
    if (listeners.size === 0) window.removeEventListener('popstate', onPopState);
  };
}

export function navigate(to: string, options: { replace?: boolean } = {}): void {
  if (!options.replace && ask(to, () => navigate(to))) return;
  if (options.replace) window.history.replaceState(null, '', to);
  else window.history.pushState(null, '', to);
  notify();
}

export interface RouteLocation {
  pathname: string;
  query: URLSearchParams;
}

export function useLocation(): RouteLocation {
  const current = useSyncExternalStore(subscribe, snapshot, snapshot);
  // Origin + path, not new URL(path, origin): a path starting with "//" would otherwise name another host.
  const url = new URL(window.location.origin + current);
  return { pathname: url.pathname, query: url.searchParams };
}

type LinkProps = AnchorHTMLAttributes<HTMLAnchorElement> & { to: string };

/** An ordinary anchor (keyboard, middle-click and "open in new tab" keep working) with client-side navigation. */
export function Link({ to, onClick, ...props }: LinkProps) {
  const handleClick = (event: MouseEvent<HTMLAnchorElement>) => {
    onClick?.(event);
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    navigate(to);
  };
  return <a href={to} onClick={handleClick} {...props} />;
}
