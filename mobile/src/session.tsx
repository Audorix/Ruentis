import Constants from 'expo-constants';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { AppState } from 'react-native';
import type { AuthConfigurationResponse, CurrentUserResponse } from '@contracts';
import { accountOn, unsentOn } from './accounts';
import type { ApiClient } from './api/client';
import { isConfiguration, ruentis } from './api/ruentis';
import type { BlockedIds } from './blocking';
import { finishSignIn, onArrived, openSignIn, takeArrived } from './browserSignIn';
import { errorText } from './i18n';
import type { LocalStore } from './localStore';
import { OfflineCopy } from './offline';
import type { Outbox } from './outbox';
import { onTokenChange, syncPush, type PushState } from './push';
import { Realtime } from './realtime/realtime';
import { trackDeliveries } from './receipts';
import { isSignedIn, servers, useServers } from './servers';
import { answerWithin, checkSession, type SessionState } from './sessionCheck';
import { accountDeleted, sessionEnded, signOutOf, tellSignedOut } from './signingOut';
import { checkVersions, type VersionState } from './versions';

const appVersion = Constants.expoConfig?.version ?? null;
/** How long the app waits for the server before it opens with the chats kept on the phone. */
const openWithinMs = 4000;

/** Phase 133: the session was ended elsewhere or expired. */
export interface EndedSession {
  email: string;
  /** Messages still waiting on this phone for the person to sign in again. */
  unsent: number;
}

interface Session {
  ready: boolean;
  /** The open server (Phase 128); the others are in servers.ts. */
  server: string | null;
  api: ApiClient | null;
  realtime: Realtime | null;
  user: CurrentUserResponse | null;
  /** Drafts and unsent messages of the signed-in account, kept on the device. */
  store: LocalStore | null;
  outbox: Outbox | null;
  /** The last chats, kept on the phone to read without a connection (Phase 133). */
  copy: OfflineCopy;
  ended: EndedSession | null;
  /** Push notifications on this phone (Phase 74); null until checked after signing in. */
  push: PushState | null;
  setPush: (state: PushState) => void;
  /** Replaces the signed-in user after changing preferences. */
  setUser: (user: CurrentUserResponse) => void;
  /** Phase 131: ids of the people this account blocked. */
  blocked: BlockedIds;
  /** The server has a branding removal key: the copyright notice is hidden. */
  brandingRemoved: boolean;
  /** The server's sign-in configuration; null until it answered. */
  config: AuthConfigurationResponse | null;
  /** This app's version; null when the build does not say. */
  appVersion: string | null;
  /** Phase 135: whether the app and the server work together. */
  versions: VersionState;
  /** Asks the server again, after an update of it or of the app. */
  reloadConfig: () => Promise<void>;
  /** `code`: from the authenticator app, or a recovery code (Phase 155). */
  signIn: (email: string, password: string, code?: string, rememberDevice?: boolean) => Promise<void>;
  /** Google, Microsoft, Apple or an organization, in the phone's browser (Phase 134). */
  signInWithBrowser: (path: string) => Promise<void>;
  /** What went wrong with the last sign-in in the browser. */
  browserError: string | null;
  /** Phase 156: asks the server again what holds the person back. */
  checkUser: () => Promise<void>;
  /** Deletes the account on the server and everything of it on this phone. */
  deleteAccount: (confirmation: { password?: string; confirmEmail?: string }) => Promise<void>;
  /** Signs out of the open server only. */
  signOut: () => Promise<void>;
  signOutEverywhere: () => Promise<void>;
}

const nobody: BlockedIds = new Set();
/** Before a server is chosen there is nothing to keep. */
const noCopy = new OfflineCopy({ read: () => null, write: () => undefined, remove: () => undefined, clear: () => undefined });

/** What is known of the open server. It names it, so nothing of the one before shows after switching. */
interface Opened {
  server: string | null;
  ready: boolean;
  user: CurrentUserResponse | null;
  config: AuthConfigurationResponse | null;
  browserError: string | null;
  push: PushState | null;
}

const closed = (server: string | null): Opened => ({ server, ready: false, user: null, config: null, browserError: null, push: null });

const SessionContext = createContext<Session | null>(null);

/**
 * The open server and who is signed in there. The session itself is the server's cookie, kept by the
 * platform's cookie store for each server; their addresses are kept in secure storage (servers.ts).
 */
export function SessionProvider({ children }: { children: ReactNode }) {
  const { current: server, servers: saved } = useServers();
  const [opened, setOpened] = useState(() => closed(server));
  const { ready, user, config, browserError, push } = opened.server === server ? opened : closed(server);
  /** What is learned about a server counts only while it is the open one. */
  const learn = useCallback((at: string | null, what: Partial<Opened>) => setOpened((o) => (o.server === at ? { ...o, ...what } : o)), []);
  const brandingRemoved = config?.brandingRemoved === true;
  const versions = useMemo(() => checkVersions(config, appVersion), [config]);
  const [blocked, setBlocked] = useState<BlockedIds>(nobody);
  const api = server ? accountOn(server).api : null;
  const copy = server ? accountOn(server).copy : noCopy;
  const userId = user?.id ?? null;
  const realtime = useMemo(() => (server && userId ? new Realtime(server) : null), [server, userId]);
  /** Phase 156: until the person uses two-step sign-in, the server answers nothing but their account. */
  const heldBack = user?.twoStepRule?.appBlocked === true;
  /** Who is signed in right now, for answers that arrive later; null while signing out. */
  const current = useRef<CurrentUserResponse | null>(null);
  const { store, outbox } = server && userId ? unsentOn(server, userId) : { store: null, outbox: null };

  const entry = saved.find((s) => s.address === server);
  const before = !user && entry?.ended ? entry.person : null;
  const endedId = before?.id;
  const endedEmail = before?.email;
  const ended = useMemo<EndedSession | null>(
    () => (server && endedId && endedEmail ? { email: endedEmail, unsent: unsentOn(server, endedId).store.allOutbox().length } : null),
    [server, endedId, endedEmail],
  );

  /** The server confirmed this user: after signing in, on starting and after changing preferences. */
  const confirmed = useCallback(
    (at: string, next: CurrentUserResponse) => {
      accountOn(at).copy.confirm(at, next);
      servers.signedIn(at, next);
      if (servers.current().current === at) current.current = next;
      learn(at, { user: next });
    },
    [learn],
  );

  const endSession = useCallback(
    (at: string) => {
      if (servers.current().current === at) current.current = null;
      sessionEnded(at);
      learn(at, { user: null });
    },
    [learn],
  );

  /** The browser came back from a sign-in: exchanges its code for a session. */
  const finishBrowser = useCallback(
    async (client: ApiClient, address: string) => {
      if (current.current) return;
      try {
        const next = await finishSignIn(client, address);
        if (!next) return;
        confirmed(client.baseUrl, next);
        learn(client.baseUrl, { browserError: null });
      } catch (error) {
        learn(client.baseUrl, { browserError: errorText(error) });
      }
    },
    [confirmed, learn],
  );

  /** The app starts; afterwards, servers are opened by switching. */
  const starting = useRef(true);
  useEffect(() => {
    const first = starting.current;
    starting.current = false;
    let left = false;
    current.current = null;
    setOpened(closed(server));
    void (async () => {
      if (server) {
        const client = accountOn(server).api;
        if (servers.current().leaving.includes(server)) {
          await tellSignedOut(server);
        } else {
          const last = accountOn(server).copy.lastUser(server);
          const apply = (answer: SessionState) => {
            if (answer.state === 'user') confirmed(server, answer.user);
            else if (answer.state === 'ended') endSession(server);
          };
          const check = checkSession(client);
          // Switching shows the kept chats at once; its session was watched until now.
          const answer = last ? await answerWithin(check, first ? openWithinMs : 0) : await check;
          if (left) return;
          if (answer.state !== 'unknown') {
            apply(answer);
          } else if (last) {
            // No connection, or a slow one: the app opens with what it kept.
            servers.signedIn(server, last);
            current.current = last;
            learn(server, { user: last });
            void check.then((late) => {
              if (!left && current.current === last) apply(late);
            });
          }
        }
        // The system closed the app while the browser was in front: the sign-in still finishes.
        const arrived = left ? null : takeArrived();
        if (arrived) await finishBrowser(client, arrived);
      }
      if (!left) learn(server, { ready: true });
    })();
    return () => {
      left = true;
    };
  }, [server, learn, confirmed, endSession, finishBrowser]);

  // Servers that could not be told of a sign-out, also those no longer in the list.
  useEffect(() => {
    const { leaving, current: open } = servers.current();
    for (const address of leaving) if (address !== open) void tellSignedOut(address);
  }, []);

  useEffect(() => {
    if (ready && api) return onArrived((address) => void finishBrowser(api, address));
  }, [ready, api, finishBrowser]);

  const checkUser = useCallback(async () => {
    if (!api || !server || !current.current) return;
    const answer = await checkSession(api);
    const who = current.current;
    // Signed out, or another server was opened meanwhile.
    if (!who || servers.current().current !== server) return;
    if (answer.state === 'user' && answer.user.id === who.id) confirmed(server, answer.user);
    else if (answer.state !== 'unknown') endSession(server);
  }, [api, server, confirmed, endSession]);

  // Phase 133: the server refused a call, or live updates broke off: is the session still there?
  useEffect(() => {
    if (!api || !server || !realtime) return;
    let checking = false;
    const check = () => {
      if (checking) return;
      checking = true;
      void checkUser().finally(() => {
        checking = false;
      });
    };
    const answered = (status: number) => {
      if (status === 401) check();
      else realtime.retryNow();
    };
    api.onAnswer = answered;
    api.onHeldBack = () => {
      if (!current.current?.twoStepRule?.appBlocked) check();
    };
    const offs = [realtime.onLost(check), realtime.onReconnected(check)];
    return () => {
      if (api.onAnswer === answered) api.onAnswer = null;
      api.onHeldBack = null;
      offs.forEach((off) => off());
    };
  }, [api, server, realtime, checkUser]);

  /** The server the configuration belongs to: a late answer of another one is not used. */
  const asked = useRef<ApiClient | null>(null);
  const reloadConfig = useCallback(async () => {
    if (!api) return;
    asked.current = api;
    try {
      const next = await ruentis.config(api);
      // Something else that answered in its place says nothing about the server.
      if (asked.current === api && isConfiguration(next)) learn(api.baseUrl, { config: next });
    } catch {
      // Offline: what was known stays.
    }
  }, [api, learn]);

  useEffect(() => {
    asked.current = null;
    void reloadConfig();
    return realtime?.onReconnected(() => void reloadConfig());
  }, [reloadConfig, realtime]);

  useEffect(() => {
    if (realtime) void (heldBack ? realtime.hold() : realtime.release());
  }, [realtime, heldBack]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.start();
    return () => void realtime.stop();
  }, [realtime]);

  // Who is blocked: loaded after signing in, and again when it changed here or on another device.
  useEffect(() => {
    // Until the server answers, the list kept on the phone: their messages stay hidden offline too.
    setBlocked(realtime ? new Set(copy.blocked()) : nobody);
    if (!api || !realtime) return;
    let current = true;
    const load = () =>
      void ruentis.blockedPeople(api).then(
        (people) => {
          if (!current) return;
          const ids = people.map((p) => p.user.id);
          setBlocked(new Set(ids));
          copy.setBlocked(ids);
        },
        () => undefined, // offline: loaded again on reconnecting
      );
    load();
    const offs = [realtime.onContactsChanged(load), realtime.onReconnected(load)];
    return () => {
      current = false;
      offs.forEach((off) => off());
    };
  }, [api, realtime, copy]);

  useEffect(() => (api && realtime && userId ? trackDeliveries(api, realtime, copy, userId) : undefined), [api, realtime, userId, copy]);

  // Unsent messages go out again when the app starts, returns to the foreground or reconnects.
  // In the background the live connection closes, so the server sends push notifications instead.
  useEffect(() => {
    if (!outbox) return;
    void outbox.flush();
    const foreground = AppState.addEventListener('change', (state) => {
      if (state === 'active') {
        void realtime?.resume();
        void outbox.flush();
      } else if (state === 'background') {
        void realtime?.pause();
      }
    });
    const offReconnect = realtime?.onReconnected(() => void outbox.flush());
    return () => {
      foreground.remove();
      offReconnect?.();
    };
  }, [outbox, realtime]);

  // Push: registered after signing in (asking for permission the first time), and again when the token changes.
  useEffect(() => {
    if (!api || !server || !userId) return;
    let current = true;
    let known = false;
    const sync = () => {
      if (known) return;
      syncPush(api, server, userId).then(
        (state) => {
          known = true;
          if (current) learn(server, { push: state });
        },
        () => undefined, // offline: checked again once connected
      );
    };
    sync();
    const offReconnect = realtime?.onReconnected(sync);
    const offToken = onTokenChange(api, server, userId);
    return () => {
      current = false;
      offToken();
      offReconnect?.();
      learn(server, { push: null });
    };
  }, [api, server, userId, realtime, learn]);

  const setPush = useCallback((state: PushState) => learn(server, { push: state }), [server, learn]);

  const signIn = useCallback(async (email: string, password: string, code?: string, rememberDevice?: boolean) => {
    if (!api || !server) return;
    learn(server, { browserError: null });
    confirmed(server, await ruentis.signIn(api, email, password, code, rememberDevice));
  }, [api, server, confirmed, learn]);

  const signInWithBrowser = useCallback(async (path: string) => {
    if (!api) return;
    learn(api.baseUrl, { browserError: null });
    const address = await openSignIn(api, path);
    if (address) await finishBrowser(api, address);
  }, [api, finishBrowser, learn]);

  const deleteAccount = useCallback(async (confirmation: { password?: string; confirmEmail?: string }) => {
    if (!api || !server) return;
    await ruentis.deleteAccount(api, confirmation);
    current.current = null;
    await accountDeleted(server);
    learn(server, { user: null });
  }, [api, server, learn]);

  const signOut = useCallback(async () => {
    if (!server) return;
    current.current = null;
    await signOutOf(server);
    learn(server, { user: null });
  }, [server, learn]);

  const signOutEverywhere = useCallback(async () => {
    const others = servers.current().servers.filter((s) => isSignedIn(s) && s.address !== server);
    await Promise.all([signOut(), ...others.map((s) => signOutOf(s.address))]);
  }, [server, signOut]);

  const updateUser = useCallback((next: CurrentUserResponse) => server && confirmed(server, next), [server, confirmed]);

  const value = useMemo(
    () => ({ ready, server, api, realtime, user, store, outbox, copy, ended, push, setPush, setUser: updateUser, blocked, brandingRemoved, config, appVersion, versions, reloadConfig, signIn, signInWithBrowser, browserError, checkUser, deleteAccount, signOut, signOutEverywhere }),
    [ready, server, api, realtime, user, store, outbox, copy, ended, push, setPush, updateUser, blocked, brandingRemoved, config, versions, reloadConfig, signIn, signInWithBrowser, browserError, checkUser, deleteAccount, signOut, signOutEverywhere],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): Session {
  const session = useContext(SessionContext);
  if (!session) throw new Error('useSession outside SessionProvider');
  return session;
}
