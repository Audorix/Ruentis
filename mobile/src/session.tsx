import Constants from 'expo-constants';
import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { AppState } from 'react-native';
import type { AuthConfigurationResponse, CurrentUserResponse } from '@contracts';
import { ApiClient, ApiError } from './api/client';
import { isConfiguration, ruentis } from './api/ruentis';
import type { BlockedIds } from './blocking';
import { finishSignIn, onArrived, openSignIn, takeArrived } from './browserSignIn';
import { appLock } from './appLock';
import { clearDownloads } from './files';
import { errorText, language } from './i18n';
import { fileBacking, LocalStore, storeFileName } from './localStore';
import { deviceFolder, OfflineCopy } from './offline';
import { Outbox } from './outbox';
import { forgetDevice, onTokenChange, syncPush, type PushState } from './push';
import { Realtime } from './realtime/realtime';
import { Deliveries } from './receipts';
import { serverKey, setActing, signOutKey } from './savedSession';
import { answerWithin, checkSession, type SessionState } from './sessionCheck';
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
  chooseServer: (address: string) => Promise<void>;
  forgetServer: () => Promise<void>;
  /** `code`: from the authenticator app, or a recovery code (Phase 155). */
  signIn: (email: string, password: string, code?: string, rememberDevice?: boolean) => Promise<void>;
  /** Google, Microsoft, Apple or an organization, in the phone's browser (Phase 134). */
  signInWithBrowser: (path: string) => Promise<void>;
  /** What went wrong with the last sign-in in the browser. */
  browserError: string | null;
  /** Deletes the account on the server and everything of it on this phone. */
  /** Phase 156: asks the server again what holds the person back. */
  checkUser: () => Promise<void>;
  deleteAccount: (confirmation: { password?: string; confirmEmail?: string }) => Promise<void>;
  signOut: () => Promise<void>;
}

const nobody: BlockedIds = new Set();
const SessionContext = createContext<Session | null>(null);

/**
 * The chosen server and who is signed in. The session itself is the server's cookie, kept by the
 * platform's cookie store; the server address is kept in secure storage.
 */
export function SessionProvider({ children }: { children: ReactNode }) {
  const [ready, setReady] = useState(false);
  const [server, setServer] = useState<string | null>(null);
  const [user, setUser] = useState<CurrentUserResponse | null>(null);
  const [config, setConfig] = useState<AuthConfigurationResponse | null>(null);
  const brandingRemoved = config?.brandingRemoved === true;
  const versions = useMemo(() => checkVersions(config, appVersion), [config]);
  const [browserError, setBrowserError] = useState<string | null>(null);
  const [blocked, setBlocked] = useState<BlockedIds>(nobody);
  const [push, setPush] = useState<PushState | null>(null);
  const api = useMemo(() => (server ? new ApiClient(server, undefined, () => language) : null), [server]);
  const asking = useRef(api);
  asking.current = api;
  const userId = user?.id ?? null;
  const realtime = useMemo(() => (server && userId ? new Realtime(server) : null), [server, userId]);
  /** Phase 156: until the person uses two-step sign-in, the server answers nothing but their account. */
  const heldBack = user?.twoStepRule?.appBlocked === true;
  const [copy] = useState(() => new OfflineCopy(deviceFolder()));
  const [ended, setEnded] = useState<EndedSession | null>(null);
  /** Who is signed in right now, for answers that arrive later; null while signing out. */
  const current = useRef<CurrentUserResponse | null>(null);
  const store = useMemo(() => (server && userId ? new LocalStore(fileBacking(storeFileName(server, userId))) : null), [server, userId]);
  const outbox = useMemo(() => (store && api ? new Outbox(store, api) : null), [store, api]);

  // Phase 138: notification buttons act for whoever is signed in here.
  useEffect(() => {
    if (ready) setActing(api && store && outbox ? { api, store, outbox } : null);
  }, [ready, api, store, outbox]);

  /** The server confirmed this user: after signing in, on starting and after changing preferences. */
  const confirmed = useCallback(
    (at: string, next: CurrentUserResponse) => {
      current.current = next;
      copy.confirm(at, next);
      setEnded(null);
      setUser(next);
    },
    [copy],
  );

  /** Erases the messages and files kept on the phone; drafts and unsent messages stay. */
  const forgetChats = useCallback(() => {
    copy.clear();
    clearDownloads();
    void Notifications.dismissAllNotificationsAsync().catch(() => undefined);
  }, [copy]);

  const endSession = useCallback(
    (at: string, who: CurrentUserResponse) => {
      current.current = null;
      forgetChats();
      setEnded({ email: who.email, unsent: new LocalStore(fileBacking(storeFileName(at, who.id))).allOutbox().length });
      setUser(null);
    },
    [forgetChats],
  );

  /** The browser came back from a sign-in: exchanges its code for a session. */
  const finishBrowser = useCallback(
    async (client: ApiClient, address: string) => {
      if (current.current) return;
      try {
        const next = await finishSignIn(client, address);
        if (!next) return;
        await SecureStore.deleteItemAsync(signOutKey);
        confirmed(client.baseUrl, next);
        setBrowserError(null);
      } catch (error) {
        setBrowserError(errorText(error));
      }
    },
    [confirmed],
  );

  useEffect(() => {
    void (async () => {
      const saved = await SecureStore.getItemAsync(serverKey).catch(() => null);
      if (saved) {
        const client = new ApiClient(saved, undefined, () => language);
        setServer(saved);
        if ((await SecureStore.getItemAsync(signOutKey).catch(() => null)) === saved) {
          await finishSignOut(client);
        } else {
          const last = copy.lastUser(saved);
          const apply = (answer: SessionState) => {
            if (answer.state === 'user') confirmed(saved, answer.user);
            else if (answer.state === 'ended' && last) endSession(saved, last);
          };
          const check = checkSession(client);
          const answer = last ? await answerWithin(check, openWithinMs) : await check;
          if (answer.state !== 'unknown') {
            apply(answer);
          } else if (last) {
            // No connection, or a slow one: the app opens with what it kept.
            current.current = last;
            setUser(last);
            void check.then((late) => {
              if (current.current === last) apply(late);
            });
          }
        }
        // The system closed the app while the browser was in front: the sign-in still finishes.
        const arrived = takeArrived();
        if (arrived) await finishBrowser(client, arrived);
      }
      setReady(true);
    })();
  }, [copy, confirmed, endSession, finishBrowser]);

  useEffect(() => {
    if (ready && api) return onArrived((address) => void finishBrowser(api, address));
  }, [ready, api, finishBrowser]);

  const checkUser = useCallback(async () => {
    if (!api || !server || !current.current) return;
    const answer = await checkSession(api);
    const who = current.current;
    // Signed out, or another server was chosen meanwhile.
    if (!who || asking.current !== api) return;
    if (answer.state === 'user' && answer.user.id === who.id) confirmed(server, answer.user);
    else if (answer.state !== 'unknown') endSession(server, who);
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
    api.onAnswer = (status) => {
      if (status === 401) check();
      else realtime.retryNow();
    };
    api.onHeldBack = () => {
      if (!current.current?.twoStepRule?.appBlocked) check();
    };
    const offs = [realtime.onLost(check), realtime.onReconnected(check)];
    return () => {
      api.onAnswer = null;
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
      if (asked.current === api && isConfiguration(next)) setConfig(next);
    } catch {
      // Offline: what was known stays.
    }
  }, [api]);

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

  // Phase 140: the authors see that their messages reached this phone.
  useEffect(() => {
    if (!api || !realtime || !userId) return;
    const deliveries = new Deliveries((id, sequence) => ruentis.markDelivered(api, id, sequence), userId);
    const offs = [realtime.onMessage((type, event) => type === 'MessageCreated' && deliveries.arrived(event)), copy.onList((list) => deliveries.listed(list))];
    return () => {
      offs.forEach((off) => off());
      deliveries.stop();
    };
  }, [api, realtime, userId, copy]);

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
    if (!api || !server || !userId) {
      setPush(null);
      return;
    }
    let current = true;
    let known = false;
    const sync = () => {
      if (known) return;
      syncPush(api, server, userId).then(
        (state) => {
          known = true;
          if (current) setPush(state);
        },
        () => current && setPush(null), // offline: checked again once connected
      );
    };
    sync();
    const offReconnect = realtime?.onReconnected(sync);
    const offToken = onTokenChange(api, server, userId);
    return () => {
      current = false;
      offToken();
      offReconnect?.();
    };
  }, [api, server, userId, realtime]);

  const chooseServer = useCallback(async (address: string) => {
    await SecureStore.setItemAsync(serverKey, address);
    current.current = null;
    setEnded(null);
    setConfig(null);
    setBrowserError(null);
    setUser(null);
    setServer(address);
  }, []);

  const forgetServer = useCallback(async () => {
    await SecureStore.deleteItemAsync(serverKey);
    current.current = null;
    forgetChats();
    setEnded(null);
    setConfig(null);
    setBrowserError(null);
    setUser(null);
    setServer(null);
  }, [forgetChats]);

  const signIn = useCallback(async (email: string, password: string, code?: string, rememberDevice?: boolean) => {
    if (!api || !server) return;
    setBrowserError(null);
    const next = await ruentis.signIn(api, email, password, code, rememberDevice);
    await SecureStore.deleteItemAsync(signOutKey);
    confirmed(server, next);
  }, [api, server, confirmed]);

  const signInWithBrowser = useCallback(async (path: string) => {
    if (!api) return;
    setBrowserError(null);
    const address = await openSignIn(api, path);
    if (address) await finishBrowser(api, address);
  }, [api, finishBrowser]);

  const deleteAccount = useCallback(async (confirmation: { password?: string; confirmEmail?: string }) => {
    if (!api) return;
    await ruentis.deleteAccount(api, confirmation);
    current.current = null;
    store?.clear();
    forgetChats();
    appLock.reset();
    setUser(null);
  }, [api, store, forgetChats]);

  const signOut = useCallback(async () => {
    current.current = null;
    if (api && server) {
      // Remembered first: without a connection, or if the app is closed now, the next start tells the server.
      await SecureStore.setItemAsync(signOutKey, server);
    }
    store?.clear();
    forgetChats();
    if (api) {
      await forgetDevice(api);
      await finishSignOut(api);
    }
    appLock.reset();
    setUser(null);
  }, [api, server, store, forgetChats]);

  const updateUser = useCallback((next: CurrentUserResponse) => server && confirmed(server, next), [server, confirmed]);

  const value = useMemo(
    () => ({ ready, server, api, realtime, user, store, outbox, copy, ended, push, setPush, setUser: updateUser, blocked, brandingRemoved, config, appVersion, versions, reloadConfig, chooseServer, forgetServer, signIn, signInWithBrowser, browserError, checkUser, deleteAccount, signOut }),
    [ready, server, api, realtime, user, store, outbox, copy, ended, push, updateUser, blocked, brandingRemoved, config, versions, reloadConfig, chooseServer, forgetServer, signIn, signInWithBrowser, browserError, checkUser, deleteAccount, signOut],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

/** Ends the session on the server; without an answer it stays noted for the next start. */
async function finishSignOut(api: ApiClient): Promise<void> {
  try {
    await ruentis.signOut(api);
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 401) return;
  }
  await SecureStore.deleteItemAsync(signOutKey);
}

export function useSession(): Session {
  const session = useContext(SessionContext);
  if (!session) throw new Error('useSession outside SessionProvider');
  return session;
}
