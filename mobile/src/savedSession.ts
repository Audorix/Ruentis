import * as SecureStore from 'expo-secure-store';
import { ApiClient } from './api/client';
import { language } from './i18n';
import { fileBacking, LocalStore, storeFileName } from './localStore';
import { deviceFolder, OfflineCopy } from './offline';
import { Outbox } from './outbox';

export const serverKey = 'knocktwice.server';
/** The server a person signed out of without a connection: it is told at the next start. */
export const signOutKey = 'knocktwice.signout';

/** What is needed to act for the signed-in person. */
export interface Acting {
  api: ApiClient;
  store: LocalStore;
  outbox: Outbox;
}

let running: Acting | null | undefined;

/** The open app says who is signed in, or null for nobody: there must be only one writer of the store's file. */
export function setActing(acting: Acting | null): void {
  running = acting;
}

/**
 * Who a notification button acts for (Phase 138): the open app's session or, when Android started
 * the app without screens, the one saved on the phone. Null when nobody is signed in.
 */
export async function acting(): Promise<Acting | null> {
  if (running !== undefined) return running;
  const server = await SecureStore.getItemAsync(serverKey);
  if (!server || (await SecureStore.getItemAsync(signOutKey)) === server) return null;
  const user = new OfflineCopy(deviceFolder()).lastUser(server);
  if (!user) return null;
  const api = new ApiClient(server, undefined, () => language);
  const store = new LocalStore(fileBacking(storeFileName(server, user.id)));
  return { api, store, outbox: new Outbox(store, api) };
}
