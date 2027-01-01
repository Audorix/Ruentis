import { ApiClient } from './api/client';
import { language } from './i18n';
import { fileBacking, LocalStore, storeFileName } from './localStore';
import { deviceFolder, OfflineCopy } from './offline';
import { Outbox } from './outbox';
import { servers } from './servers';

/**
 * What the app keeps of each server (Phase 128). There is one of everything per server, whoever asks: the
 * screens, the connection to a server that is not on the screen, and a notification's button. Two writers
 * of the same file would undo each other's changes.
 */
export interface Account {
  api: ApiClient;
  /** The last chats, kept on the phone to read without a connection (Phase 133). */
  copy: OfflineCopy;
}

/** Drafts and unsent messages of one person on one server. */
export interface Unsent {
  store: LocalStore;
  outbox: Outbox;
}

const accounts = new Map<string, Account>();
const unsent = new Map<string, Unsent>();

export function accountOn(server: string): Account {
  let account = accounts.get(server);
  if (!account) {
    account = { api: new ApiClient(server, undefined, () => language), copy: new OfflineCopy(deviceFolder(server)) };
    accounts.set(server, account);
  }
  return account;
}

export function unsentOn(server: string, userId: string): Unsent {
  const name = storeFileName(server, userId);
  let kept = unsent.get(name);
  if (!kept) {
    const store = new LocalStore(fileBacking(name));
    kept = { store, outbox: new Outbox(store, accountOn(server).api) };
    unsent.set(name, kept);
  }
  return kept;
}

/** What is needed to act for the signed-in person. */
export interface Acting extends Unsent {
  api: ApiClient;
}

/**
 * Who a notification button acts for (Phase 138), also when Android started the app without screens: the
 * person signed in on the notification's server. Null when nobody is.
 */
export async function acting(server: string | null = servers.current().current): Promise<Acting | null> {
  if (!server || !servers.find(server) || servers.current().leaving.includes(server)) return null;
  const { api, copy } = accountOn(server);
  const user = copy.lastUser(server);
  return user && { api, ...unsentOn(server, user.id) };
}
