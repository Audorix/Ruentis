import type { CurrentUserResponse } from '@contracts';
import * as SecureStore from 'expo-secure-store';
import { useSyncExternalStore } from 'react';

/** Who uses a server on this phone. */
export interface ServerPerson {
  id: string;
  email: string;
  name: string;
}

export interface SavedServer {
  address: string;
  /** Who is signed in there, or was until the session ended; null before the first sign-in and after signing out. */
  person: ServerPerson | null;
  /** The session expired or was ended elsewhere: messages may still wait for the same person. */
  ended: boolean;
  /** Somebody has signed in there. An address that was only tried leaves the list by itself. */
  used: boolean;
}

export interface ServerListState {
  /** The server whose chats are on the screen. */
  current: string | null;
  servers: readonly SavedServer[];
  /** Signed out of without a connection: they are told at the next start, also when they left the list. */
  leaving: readonly string[];
}

/** While the app is open it is connected to all of them. */
export const maxServers = 10;

export const isSignedIn = (server: SavedServer): boolean => !!server.person && !server.ended;

const listKey = 'ruentis.servers';
/** Until 1.3 the app knew one server, kept under these names. */
const oldServerKey = 'ruentis.server';
const oldSignOutKey = 'ruentis.signout';

export interface ServerBacking {
  read(): string | null;
  write(text: string): void;
}

const secure: ServerBacking = {
  read: () => {
    const saved = SecureStore.getItem(listKey);
    if (saved) return saved;
    const server = SecureStore.getItem(oldServerKey);
    if (!server) return null;
    const signedOut = SecureStore.getItem(oldSignOutKey);
    const text = JSON.stringify({ current: server, servers: [{ address: server, person: null, ended: false, used: true }], leaving: signedOut ? [signedOut] : [] });
    SecureStore.setItem(listKey, text);
    for (const key of [oldServerKey, oldSignOutKey]) void SecureStore.deleteItemAsync(key).catch(() => undefined);
    return text;
  },
  write: (text) => SecureStore.setItem(listKey, text),
};

const empty: ServerListState = { current: null, servers: [], leaving: [] };

function parse(text: string | null): ServerListState {
  try {
    const saved = text ? (JSON.parse(text) as Partial<ServerListState>) : null;
    const servers = (saved?.servers ?? []).filter((s) => typeof s?.address === 'string');
    return {
      current: servers.some((s) => s.address === saved?.current) ? saved!.current! : (servers[0]?.address ?? null),
      servers,
      leaving: saved?.leaving ?? [],
    };
  } catch {
    return empty;
  }
}

const hostName = (address: string) => /^https?:\/\/(\[[^\]]+\]|[^/:]+)/i.exec(address)?.[1]?.toLowerCase() ?? address;

/** The servers this phone uses (Phase 128), and which one is open. */
export class ServerList {
  private state: ServerListState;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly backing: ServerBacking) {
    try {
      this.state = parse(backing.read());
    } catch {
      this.state = empty;
    }
  }

  readonly current = (): ServerListState => this.state;
  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  find(address: string | null): SavedServer | null {
    return this.state.servers.find((s) => s.address === address) ?? null;
  }

  /**
   * A server in the list with the same name but another port, or with http instead of https. Phones keep one
   * sign-in per name, so signing in on one would sign the other out.
   */
  sameName(address: string): SavedServer | null {
    return this.state.servers.find((s) => s.used && s.address !== address && hostName(s.address) === hostName(address)) ?? null;
  }

  /** Shows this server; a new one joins the list. */
  open(address: string): void {
    const { current, servers } = this.state;
    if (current === address) return;
    const kept = servers.filter((s) => s.used || s.address === address);
    this.set({
      current: address,
      servers: kept.some((s) => s.address === address) ? kept : [...kept, { address, person: null, ended: false, used: false }],
    });
  }

  signedIn(address: string, user: Pick<CurrentUserResponse, 'id' | 'email' | 'displayName'>): void {
    const person = { id: user.id, email: user.email, name: user.displayName };
    const saved = this.find(address);
    const same = saved?.person && isSignedIn(saved) && saved.person.id === person.id && saved.person.email === person.email && saved.person.name === person.name;
    if (!saved || (same && !this.state.leaving.includes(address))) return;
    this.change(address, { person, ended: false, used: true }, { leaving: this.state.leaving.filter((a) => a !== address) });
  }

  ended(address: string): void {
    if (this.find(address)?.person) this.change(address, { ended: true });
  }

  /** Noted before the server is told: without a connection, or if the app is closed now, the next start tells it. */
  signedOut(address: string, tellServer: boolean): void {
    const others = this.state.leaving.filter((a) => a !== address);
    this.change(address, { person: null, ended: false }, { leaving: tellServer ? [...others, address] : others });
  }

  /** The server knows that the person signed out. */
  told(address: string): void {
    if (this.state.leaving.includes(address)) this.set({ leaving: this.state.leaving.filter((a) => a !== address) });
  }

  /** Takes a server off the list. If it was open, another one is, preferably one the person is signed in on. */
  remove(address: string): void {
    const servers = this.state.servers.filter((s) => s.address !== address);
    const current = this.state.current === address ? ((servers.find(isSignedIn) ?? servers[0])?.address ?? null) : this.state.current;
    this.set({ servers, current });
  }

  private change(address: string, change: Partial<SavedServer>, more: Partial<ServerListState> = {}): void {
    this.set({ ...more, servers: this.state.servers.map((s) => (s.address === address ? { ...s, ...change } : s)) });
  }

  private set(change: Partial<ServerListState>): void {
    this.state = { ...this.state, ...change };
    try {
      this.backing.write(JSON.stringify(this.state));
    } catch {
      // Not kept: the app works until it is closed.
    }
    this.listeners.forEach((listener) => listener());
  }
}

export const servers = new ServerList(secure);

export const useServers = (): ServerListState => useSyncExternalStore(servers.subscribe, servers.current);
