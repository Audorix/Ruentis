import { appAddress, arrive, returnAddress } from '@/browserSignIn';
import { shareAddress, shareArrived } from '@/incomingShare';

/**
 * Links that open the app. Coming back from a sign-in in the browser (Phase 134) opens no screen of
 * its own: the session finishes it, and the screen that is open stays. The same goes for something
 * another app shares (Phase 142): IncomingShares asks for the chat.
 */
export function redirectSystemPath({ path, initial }: { path: string; initial: boolean }): string | null {
  const ours = path.startsWith(returnAddress);
  if (ours) arrive(path);
  const shared = path.startsWith(shareAddress);
  if (shared) shareArrived();
  return ours || shared || path.startsWith(appAddress) ? (initial ? '/' : null) : path;
}
