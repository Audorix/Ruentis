import { unreadTotal } from '@shared/notificationRules';
import type { ConversationSummaryResponse } from '@contracts';
import * as Notifications from 'expo-notifications';
import { router, usePathname } from 'expo-router';
import { useEffect, useRef } from 'react';
import { AppState, Platform } from 'react-native';
import { isAt, placeOf } from './banners';
import { setOpening, useOpening } from './linkTarget';
import { dismissPrivate, dismissRead, showBanners } from './liveBanners';
import { answerNotification, isAction, pushedMessage } from './notificationActions';
import { dismissNotices, noticeServer } from './noticeServer';
import { clearUnknownNotices } from './phoneNotice';
import { privateChatAt } from './privateChats';
import { pushTarget } from './push';
import { servers } from './servers';
import { useSession } from './session';
import { showServer } from './showServer';
import { unreadCounts } from './unread';

/**
 * Notifications while the app runs (Phases 74 and 138): opens what a tapped one is about, on its own server
 * (Phase 128), or a link (Phase 129), shows messages of other chats, keeps the number on the icon, and takes away those already read.
 */
export function LiveNotifications() {
  const { ready, server, api, user, realtime, copy, blocked, push } = useSession();
  const pathname = usePathname();

  // Tapping opens the conversation, message or thread: also when the tap started the app, once the saved sign-in is restored.
  // The start screen then leads to the chat list, which would take the place of anything opened before it.
  const handled = useRef(new Set<string>());
  const started = ready && pathname !== '/';
  const tapped = useOpening();
  // These pages are about to lead to the chat list, which would take the place of what opens before.
  const settled = started && pathname !== '/sign-in' && pathname !== '/connect';
  useEffect(() => {
    if (!started) return;
    const open = async (response: Notifications.NotificationResponse | null) => {
      if (!response) return;
      const { request, date } = response.notification;
      const key = `${request.identifier}|${date}|${response.actionIdentifier}`;
      if (handled.current.has(key)) return;
      handled.current.add(key);
      if (isAction(response)) {
        void answerNotification(response);
        // The answer opened the app (iPhone): to the chat it went to.
        if (Platform.OS === 'android' || response.userText === undefined) return;
      }
      const from = await noticeServer(request.content.data);
      // Its server may have been removed since.
      if (from && servers.find(from)) setOpening({ server: from, target: pushTarget(request.content.data?.url) });
    };
    void Notifications.getLastNotificationResponseAsync().then(open, () => undefined);
    const subscription = Notifications.addNotificationResponseReceivedListener((response) => void open(response));
    return () => subscription.remove();
  }, [started]);

  useEffect(() => {
    if (!started || !tapped) return;
    if (tapped.server !== server) {
      // Switched away again without signing in there: it is over.
      if (!tapped.shown && servers.find(tapped.server)) showServer(tapped.server);
      else setOpening(null);
    } else if (user) {
      if (!settled) return;
      setOpening(null);
      if (tapped.target) router.push(tapped.target);
    } else if (!tapped.shown) {
      setOpening({ ...tapped, shown: true });
    }
  }, [started, settled, tapped, server, user]);

  // "New message" (the server could not be reached): whoever opens the app sees what it was about.
  const signedIn = started && !!user;
  useEffect(() => {
    if (!signedIn) return;
    const clear = () => void clearUnknownNotices().catch(() => undefined);
    clear();
    const subscription = AppState.addEventListener('change', (state) => state === 'active' && clear());
    return () => subscription.remove();
  }, [signedIn]);

  // A picture lies above the chat it is from: messages there still arrive in sight (Phase 139).
  const lastPath = useRef(pathname);
  if (pathname !== '/media') lastPath.current = pathname;
  const list = useRef<readonly ConversationSummaryResponse[]>([]);
  const view = () =>
    user && push && push !== 'off' ? { user, blocked, list: list.current, place: placeOf(lastPath.current), openPrivate: privateChatAt(lastPath.current) } : null;
  const now = useRef(view);
  now.current = view;

  useEffect(() => (server && api && realtime ? showBanners(server, api, realtime, () => now.current()) : undefined), [server, api, realtime]);

  // The number on the icon counts all servers.
  useEffect(() => {
    if (!ready) return;
    const show = () => setIconCount(unreadCounts.total());
    show();
    return unreadCounts.subscribe(show);
  }, [ready]);

  // The chat list reloads whenever something is read or arrives, here or on another device.
  const userId = user?.id;
  useEffect(() => {
    if (!server || !userId) return;
    list.current = copy.list() ?? [];
    unreadCounts.set(server, unreadTotal(list.current));
    return copy.onList((next) => {
      list.current = next;
      unreadCounts.set(server, unreadTotal(next));
      dismissRead(server, next);
    });
  }, [server, userId, copy]);

  // Opening a chat, a thread or a support case takes away its notifications.
  useEffect(() => {
    if (!server) return;
    const chat = privateChatAt(pathname);
    if (chat) void dismissPrivate(server, chat);
    const place = placeOf(pathname);
    if (!place) return;
    const openCase = pathname.startsWith('/support/') ? place.conversationId : null;
    void dismissNotices(server, (data) => {
      const target = openCase ? pushTarget((data as { url?: unknown } | null)?.url) : null;
      const message = pushedMessage(data);
      return (target?.pathname === '/support/[id]' && target.params.id === openCase) || (!!message && isAt(place, message));
    });
  }, [server, pathname]);

  return null;
}

/** Android counts the notifications itself, and setting 0 there would take all of them away. */
function setIconCount(count: number): void {
  if (Platform.OS === 'ios') void Notifications.setBadgeCountAsync(count).catch(() => undefined);
}
