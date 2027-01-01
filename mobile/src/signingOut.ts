import { accountOn, unsentOn } from './accounts';
import { ApiError } from './api/client';
import { ruentis } from './api/ruentis';
import { appLock } from './appLock';
import { clearDownloads, clearPrivateFiles, clearTaken } from './files';
import { dismissNotices } from './noticeServer';
import { forgetPhoneKey } from './phoneKey';
import { forgetDevice } from './push';
import { isSignedIn, servers } from './servers';
import { unreadCounts } from './unread';

/** Erases the messages and files of a server kept on the phone; drafts and unsent messages stay. */
async function forgetChats(server: string): Promise<void> {
  accountOn(server).copy.clear();
  clearDownloads(server);
  if (servers.current().current === server) {
    // Something being written to another server keeps its pictures.
    clearTaken();
    clearPrivateFiles();
  }
  unreadCounts.set(server, 0);
  await dismissNotices(server, () => true);
}

/** Phase 133: the session of a server expired or was ended elsewhere. What was not sent waits for the same person. */
export function sessionEnded(server: string): void {
  void forgetChats(server);
  servers.ended(server);
}

function forgetUnsent(server: string): void {
  const person = servers.find(server)?.person;
  if (person) unsentOn(server, person.id).store.clear();
}

/** The lock belongs to the phone: without anybody signed in, the next person decides for themselves. */
function forgetLock(): void {
  if (!servers.current().servers.some(isSignedIn)) appLock.reset();
}

/** Signs out of one server; the others stay as they are. */
export async function signOutOf(server: string): Promise<void> {
  forgetUnsent(server);
  servers.signedOut(server, true);
  await forgetChats(server);
  await forgetDevice(accountOn(server).api, server);
  await tellSignedOut(server);
  forgetLock();
}

/** The account was deleted on the server: there is no session to end. */
export async function accountDeleted(server: string): Promise<void> {
  forgetUnsent(server);
  servers.signedOut(server, false);
  await forgetChats(server);
  await forgetPhoneKey(server);
  forgetLock();
}

/** Takes a server off the phone with everything of it. Its session is ended in the background, or at the next start. */
export function removeServer(server: string): void {
  const saved = servers.find(server);
  if (!saved) return;
  if (isSignedIn(saved)) {
    void signOutOf(server);
  } else {
    forgetUnsent(server);
    void forgetChats(server).then(() => forgetPhoneKey(server));
  }
  servers.remove(server);
}

const telling = new Map<string, Promise<void>>();

/** Ends the session on the server; without an answer it stays noted for the next start. */
export function tellSignedOut(server: string): Promise<void> {
  let running = telling.get(server);
  if (!running) {
    running = tell(server).finally(() => telling.delete(server));
    telling.set(server, running);
  }
  return running;
}

async function tell(server: string): Promise<void> {
  try {
    await ruentis.signOut(accountOn(server).api);
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 401) return;
  }
  servers.told(server);
}
