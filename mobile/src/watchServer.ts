import type { CurrentUserResponse } from '@contracts';
import { unreadTotal } from '@shared/notificationRules';
import { AppState } from 'react-native';
import { accountOn, unsentOn } from './accounts';
import { ruentis } from './api/ruentis';
import { dismissRead, showBanners } from './liveBanners';
import { onTokenChange, syncPush, type PushState } from './push';
import { Realtime } from './realtime/realtime';
import { trackDeliveries } from './receipts';
import { servers } from './servers';
import { checkSession } from './sessionCheck';
import { sessionEnded } from './signingOut';
import { unreadCounts } from './unread';

/**
 * Phase 128: a server the person is signed in on that is not on the screen. While the app is open it stays connected, so
 * its messages show as banners and are counted, what waits there is sent, and an ended session is noticed. In the
 * background it is disconnected like the open one, and its server sends push notifications.
 */
export function watchServer(server: string, userId: string, realtime = new Realtime(server)): () => void {
  const { api, copy } = accountOn(server);
  const { outbox } = unsentOn(server, userId);
  let user: CurrentUserResponse | null = copy.lastUser(server);
  let blocked: ReadonlySet<string> = new Set(copy.blocked());
  let push: PushState | null = null;
  let stopped = false;
  let loading: ReturnType<typeof setTimeout> | null = null;

  const load = () => {
    loading ??= setTimeout(() => {
      loading = null;
      ruentis.conversations(api).then((list) => !stopped && copy.saveList(list), () => undefined);
    }, 300);
  };
  const loadBlocked = () =>
    void ruentis.blockedPeople(api).then(
      (people) => {
        if (stopped) return;
        const ids = people.map((p) => p.user.id);
        blocked = new Set(ids);
        copy.setBlocked(ids);
      },
      () => undefined,
    );

  let checking: Promise<void> | null = null;
  const check = () =>
    (checking ??= checkSession(api)
      .then((answer) => {
        if (stopped || answer.state === 'unknown') return;
        if (answer.state === 'ended' || answer.user.id !== userId) {
          sessionEnded(server);
          return;
        }
        user = answer.user;
        copy.confirm(server, user);
        servers.signedIn(server, user);
        void (user.twoStepRule?.appBlocked ? realtime.hold() : realtime.release());
      })
      .finally(() => {
        checking = null;
      }));
  /** After connecting: everything that may have changed meanwhile. */
  const refresh = async () => {
    await check();
    if (stopped || !user || user.twoStepRule?.appBlocked) return;
    load();
    loadBlocked();
    void outbox.flush();
    if (push === null) syncPush(api, server, userId).then((state) => (push = state), () => undefined);
  };

  const answered = (status: number) => {
    if (status === 401) void check();
  };
  api.onAnswer = answered;
  unreadCounts.set(server, unreadTotal(copy.list() ?? []));
  const offs = [
    copy.onList((list) => {
      unreadCounts.set(server, unreadTotal(list));
      dismissRead(server, list);
    }),
    trackDeliveries(api, realtime, copy, userId),
    showBanners(server, api, realtime, () => (user && push && push !== 'off' ? { user, blocked, list: copy.list() ?? [], place: null, openPrivate: null } : null)),
    onTokenChange(api, server, userId),
    realtime.onMessage(load),
    realtime.onConversationUpdated(load),
    realtime.onContactsChanged(loadBlocked),
    realtime.onLost(() => void check()),
    realtime.onReconnected(() => void refresh()),
  ];
  const appState = AppState.addEventListener('change', (state) => {
    if (state === 'active') void realtime.resume();
    else if (state === 'background') void realtime.pause();
  });
  void refresh().then(() => {
    if (!stopped) void realtime.start();
  });

  return () => {
    stopped = true;
    if (loading) clearTimeout(loading);
    if (api.onAnswer === answered) api.onAnswer = null;
    offs.forEach((off) => off());
    appState.remove();
    void realtime.stop();
  };
}
