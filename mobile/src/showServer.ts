import { router } from 'expo-router';
import { servers } from './servers';

/** Closes the open screens; the first one leads on: to the chats, the sign-in or the server's address. */
export function toStart(): void {
  if (router.canDismiss()) router.dismissAll();
  router.replace('/');
}

/** Shows another server (Phase 128). The one on the screen stays signed in. */
export function showServer(address: string): void {
  servers.open(address);
  toStart();
}
