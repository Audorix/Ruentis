import { appAddress, arrive, returnAddress } from '@/browserSignIn';

/**
 * Links that open the app. Coming back from a sign-in in the browser (Phase 134) opens no screen of
 * its own: the session finishes it, and the screen that is open stays.
 */
export function redirectSystemPath({ path, initial }: { path: string; initial: boolean }): string | null {
  const ours = path.startsWith(returnAddress);
  if (ours) arrive(path);
  return ours || path.startsWith(appAddress) ? (initial ? '/' : null) : path;
}
