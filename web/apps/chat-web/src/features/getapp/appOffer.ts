import { isStandalone } from '../../shared/installPrompt';

const dismissedKey = 'ruentis.open-in-app';

/** iPads call themselves Macs, but a Mac has no touch screen. */
const onPhone = () => /android|iphone|ipad|ipod/i.test(navigator.userAgent) || (/macintosh/i.test(navigator.userAgent) && navigator.maxTouchPoints > 1);

function dismissed(): boolean {
  try {
    return window.localStorage.getItem(dismissedKey) === 'no';
  } catch {
    return false;
  }
}

/** The page itself, or behind the sign-in page the one it leads back to. */
function placeOf(address: URL): string {
  return (address.pathname === '/sign-in' && address.searchParams.get('returnUrl')) || address.pathname + address.search;
}

/** Pages the app can open: a conversation or a message in it, and the invitations to organizations and channels. */
const forApp = (place: string) => /^\/conversations\?(.*&)?id=/.test(place) || /^\/(organizations|channels)\?(.*&)?show=invitations(&|$)/.test(place);

/**
 * Phase 129: the page to offer in the app, or null. On a phone, and only where a link led: people who chose the
 * browser are not asked again in every chat. The app from the stores needs an encrypted address.
 */
export function offeredPlace(): string | null {
  if (!onPhone() || !window.isSecureContext || isStandalone() || dismissed()) return null;
  const place = placeOf(new URL(window.location.href));
  const first = performance.getEntriesByType?.('navigation')[0]?.name;
  return forApp(place) && (!first || placeOf(new URL(first)) === place) ? place : null;
}

export function stayInBrowser(): void {
  try {
    window.localStorage.setItem(dismissedKey, 'no');
  } catch {
    // Asked again with the next link.
  }
}
