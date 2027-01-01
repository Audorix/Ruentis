import { appAddress, arrive, returnAddress } from '@/browserSignIn';
import { shareAddress, shareArrived } from '@/incomingShare';
import { isOpenLink, offeredPlace, offeredServer } from '@/serverLink';

/**
 * Links that open the app. Coming back from a sign-in in the browser (Phase 134) opens no screen of
 * its own: the session finishes it, and the screen that is open stays. The same goes for something
 * another app shares (Phase 142): IncomingShares asks for the chat. A link with a server's address
 * (Phase 127) opens the page that asks whether to connect to it; on a server the phone already uses,
 * that page goes on by itself to the message or invitation the link is about (Phase 129).
 */
export function redirectSystemPath({ path, initial }: { path: string; initial: boolean }): string | null {
  if (isOpenLink(path)) {
    const server = offeredServer(path);
    if (!server) return initial ? '/' : null;
    const to = offeredPlace(path);
    return `/connect?server=${encodeURIComponent(server)}${to ? `&to=${encodeURIComponent(to)}` : ''}`;
  }
  const ours = path.startsWith(returnAddress);
  if (ours) arrive(path);
  const shared = path.startsWith(shareAddress);
  if (shared) shareArrived();
  return ours || shared || path.startsWith(appAddress) ? (initial ? '/' : null) : path;
}
