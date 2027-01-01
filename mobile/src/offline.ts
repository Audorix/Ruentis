import type { ConversationEntryResponse, ConversationSummaryResponse, CurrentUserResponse } from '@contracts';
import { Directory, File, Paths } from 'expo-file-system';
import { Platform } from 'react-native';
import { shortHash } from './localStore';

/**
 * The last chats, kept on the phone so the app opens without a connection (Phase 133): who is signed
 * in, the chat list, whom they blocked, and the newest messages of the chats they opened here.
 *
 * One account per server, each server in a folder of its own (Phase 128). Signing out, a session that ended and another person erase it,
 * and so do {@link keepDays} days without hearing from the server, because a phone that is offline
 * cannot learn that its session was ended. Drafts and unsent messages are kept apart (localStore.ts).
 */
export const keepDays = 14;
export const keepChats = 30;
export const keepMessages = 50;

/** Changes when the files' form does: a copy from another version is dropped. */
const format = 1;

/** Named texts: files on the device, or memory in tests. */
export interface Folder {
  read(name: string): string | null;
  write(name: string, text: string): void;
  remove(name: string): void;
  clear(): void;
}

interface Account {
  format: number;
  server: string;
  user: CurrentUserResponse;
  /** When the server last confirmed the session (ms since epoch). */
  seenAt: number;
  blocked: string[];
  /** The chats with kept messages, last opened first. */
  opened: string[];
}

const accountFile = 'account.json';
const listFile = 'list.json';
const chatFile = (conversationId: string) => `chat-${conversationId.replace(/[^\w-]/g, '')}.json`;

export class OfflineCopy {
  private account: Account | null;
  private listText: string | null = null;
  private readonly listListeners = new Set<(list: readonly ConversationSummaryResponse[]) => void>();

  constructor(private readonly folder: Folder) {
    this.account = this.parse<Account>(accountFile);
    if (this.account && (this.account.format !== format || !this.account.user?.id)) this.clear();
  }

  /** Who used this server last, unless that is too long ago (or in the future: the clock was changed). */
  lastUser(server: string, now: number = Date.now()): CurrentUserResponse | null {
    if (!this.account) return null;
    const days = (now - this.account.seenAt) / 86_400_000;
    if (this.account.server !== server || days > keepDays || days < -1) {
      this.clear();
      return null;
    }
    return this.account.user;
  }

  /** The server confirmed who is signed in. */
  confirm(server: string, user: CurrentUserResponse, now: number = Date.now()): void {
    if (this.account && (this.account.server !== server || this.account.user.id !== user.id)) this.clear();
    this.saveAccount({ format, blocked: [], opened: [], ...this.account, server, user, seenAt: now });
  }

  blocked(): readonly string[] {
    return this.account?.blocked ?? [];
  }

  setBlocked(blocked: string[]): void {
    if (this.account) this.saveAccount({ ...this.account, blocked });
  }

  list(): ConversationSummaryResponse[] | null {
    const list = this.account && this.parse<ConversationSummaryResponse[]>(listFile);
    return Array.isArray(list) ? list : null;
  }

  /** Told about every list the server sent (Phase 138). */
  onList(listener: (list: readonly ConversationSummaryResponse[]) => void): () => void {
    this.listListeners.add(listener);
    return () => this.listListeners.delete(listener);
  }

  /** Keeps the list, and erases the messages of chats that are no longer in it. */
  saveList(list: readonly ConversationSummaryResponse[]): void {
    if (!this.account) return;
    const text = JSON.stringify(list);
    if (text !== this.listText) {
      this.write(listFile, text);
      this.listText = text;
    }
    const ids = new Set(list.map((c) => c.id));
    for (const id of this.account.opened) if (!ids.has(id)) this.removeChat(id);
    this.listListeners.forEach((l) => l(list));
  }

  chat(conversationId: string): ConversationEntryResponse[] | null {
    const entries = this.account && this.parse<ConversationEntryResponse[]>(chatFile(conversationId));
    return Array.isArray(entries) ? entries : null;
  }

  saveChat(conversationId: string, entries: readonly ConversationEntryResponse[]): void {
    if (!this.account) return;
    this.write(chatFile(conversationId), JSON.stringify(entries.slice(-keepMessages)));
    if (this.account.opened[0] === conversationId) return;
    const opened = [conversationId, ...this.account.opened.filter((id) => id !== conversationId)];
    for (const id of opened.slice(keepChats)) this.folder.remove(chatFile(id));
    this.saveAccount({ ...this.account, opened: opened.slice(0, keepChats) });
  }

  removeChat(conversationId: string): void {
    if (!this.account) return;
    this.folder.remove(chatFile(conversationId));
    this.saveAccount({ ...this.account, opened: this.account.opened.filter((id) => id !== conversationId) });
  }

  /** Nothing stays, and nothing is kept again until the server confirms a session. */
  clear(): void {
    this.account = null;
    this.listText = null;
    this.folder.clear();
  }

  private saveAccount(account: Account): void {
    this.account = account;
    this.write(accountFile, JSON.stringify(account));
  }

  private write(name: string, text: string): void {
    try {
      this.folder.write(name, text);
    } catch {
      // Storage full: the app still works, only without the copy.
    }
  }

  private parse<T>(name: string): T | null {
    try {
      const text = this.folder.read(name);
      return text ? (JSON.parse(text) as T) : null;
    } catch {
      return null;
    }
  }
}

/** On Android the app's own files (never backed up); on iPhones the cache, which iCloud backups leave out. */
export function deviceFolder(server: string): Folder {
  const place = Platform.OS === 'ios' ? Paths.cache : Paths.document;
  const directory = new Directory(place, `offline-${shortHash(server)}`);
  moveOldCopy(new Directory(place, 'offline'), directory);
  return {
    read: (name) => {
      const file = new File(directory, name);
      return file.exists ? file.textSync() : null;
    },
    write: (name, text) => {
      if (!directory.exists) directory.create({ intermediates: true });
      const file = new File(directory, name);
      if (!file.exists) file.create();
      file.writeSync(text);
    },
    remove: (name) => {
      const file = new File(directory, name);
      if (file.exists) file.delete();
    },
    clear: () => {
      if (directory.exists) directory.delete();
    },
  };
}

/** Until 1.3 the app knew one server. Its copy moves along; files opened then had no server's folder, and are opened again when needed. */
function moveOldCopy(old: Directory, next: Directory): void {
  try {
    if (!old.exists) return;
    if (next.exists) old.delete();
    else old.move(next);
    const downloads = new Directory(Paths.cache, 'attachments');
    if (downloads.exists) downloads.delete();
  } catch {
    // Without the copy the app asks the server.
  }
}
