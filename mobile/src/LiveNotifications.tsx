import type { ConversationSummaryResponse } from '@contracts';
import { unreadTotal } from '@shared/notificationRules';
import * as Notifications from 'expo-notifications';
import { router, usePathname } from 'expo-router';
import { useEffect, useRef } from 'react';
import { AppState, Platform } from 'react-native';
import { ruentis } from './api/ruentis';
import { isAt, messageBanner, placeOf, privateInviteBanner, privateMessageBanner, reminderBanner, supportBanner, type Banner } from './banners';
import { answerNotification, channelId, isAction, pushedMessage, type PushedMessage } from './notificationActions';
import { clearUnknownNotices } from './phoneNotice';
import { privateChatAt } from './privateChats';
import { pushTarget } from './push';
import { useSession } from './session';

/**
 * Notifications while the app runs (Phases 74 and 138): opens what a tapped one is about, shows
 * messages of other chats, keeps the number on the icon, and takes away those already read.
 */
export function LiveNotifications() {
  const { ready, api, user, realtime, copy, blocked, push } = useSession();
  const pathname = usePathname();

  // Tapping opens the conversation, message or thread: also when the tap started the app, once the saved sign-in is restored.
  // The start screen then leads to the chat list, which would take the place of anything opened before it.
  const handled = useRef(new Set<string>());
  const started = ready && !!user && pathname !== '/';
  useEffect(() => {
    if (!started) return;
    const open = (response: Notifications.NotificationResponse | null) => {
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
      const target = pushTarget(request.content.data?.url);
      if (target) router.push(target);
    };
    void Notifications.getLastNotificationResponseAsync().then(open, () => undefined);
    const subscription = Notifications.addNotificationResponseReceivedListener(open);
    return () => subscription.remove();
  }, [started]);

  // "New message" (the server could not be reached): whoever opens the app sees what it was about.
  useEffect(() => {
    if (!started) return;
    const clear = () => void clearUnknownNotices().catch(() => undefined);
    clear();
    const subscription = AppState.addEventListener('change', (state) => state === 'active' && clear());
    return () => subscription.remove();
  }, [started]);

  // A picture lies above the chat it is from: messages there still arrive in sight (Phase 139).
  const lastPath = useRef(pathname);
  if (pathname !== '/media') lastPath.current = pathname;
  const place = placeOf(lastPath.current);
  const openPrivate = privateChatAt(lastPath.current);
  const now = useRef({ user, blocked, place, openPrivate, allowed: false, list: [] as readonly ConversationSummaryResponse[] });
  now.current = { ...now.current, user, blocked, place, openPrivate, allowed: !!push && push !== 'off' };

  useEffect(() => {
    if (!realtime) return;
    const show = (make: (current: typeof now.current & { user: NonNullable<typeof user> }) => Banner | null) => {
      const { user: me, allowed } = now.current;
      if (!me || !allowed || AppState.currentState !== 'active') return;
      const banner = make({ ...now.current, user: me });
      if (!banner) return;
      void Notifications.scheduleNotificationAsync({
        identifier: banner.id,
        content: { title: banner.title, body: banner.body, data: banner.data, sound: true, ...(banner.category ? { categoryIdentifier: banner.category } : {}) },
        trigger: Platform.OS === 'android' ? { channelId } : null,
      }).catch(() => undefined);
    };
    const offs = [
      realtime.onMessage((type, event) => type === 'MessageCreated' && show((c) => messageBanner(event, c.list, c.user, c.blocked, c.place))),
      realtime.onReminderDue((event) => show((c) => reminderBanner(event, c.user.preferences))),
      realtime.onPrivateChat((event) => {
        if (event.status !== 'invited') void dismissPrivate(event.chatId);
        else if (api) {
          void ruentis.privateChats(api).then(
            (chats) => show((c) => privateInviteBanner(chats.find((x) => x.id === event.chatId), c.user.preferences, c.openPrivate)),
            () => undefined,
          );
        }
      }),
      realtime.onPrivateMessage((event) => show((c) => privateMessageBanner(event, c.user, c.openPrivate))),
      realtime.onSupportAssigned((event) => show((c) => supportBanner(event, c.user.preferences, c.place))),
    ];
    return () => offs.forEach((off) => off());
  }, [realtime, api]);

  // The chat list reloads whenever something is read or arrives, here or on another device.
  const userId = user?.id;
  useEffect(() => {
    if (!userId) {
      if (ready) setIconCount(0);
      return;
    }
    const update = (list: readonly ConversationSummaryResponse[]) => {
      now.current.list = list;
      setIconCount(unreadTotal(list));
      const read = new Map(list.map((c) => [c.id, c.lastReadSequence]));
      void dismiss((m) => !m.threadRootId && (read.get(m.conversationId) ?? 0) >= m.sequence);
    };
    now.current.list = copy.list() ?? [];
    return copy.onList(update);
  }, [ready, userId, copy]);

  // Opening a chat, a thread or a support case takes away its notifications.
  useEffect(() => {
    const chat = privateChatAt(pathname);
    if (chat) void dismissPrivate(chat);
    const place = placeOf(pathname);
    if (place) void dismiss((m) => isAt(place, m), pathname.startsWith('/support/') ? place.conversationId : undefined);
  }, [pathname]);

  return null;
}

/** Android counts the notifications itself, and setting 0 there would take all of them away. */
function setIconCount(count: number): void {
  if (Platform.OS === 'ios') void Notifications.setBadgeCountAsync(count).catch(() => undefined);
}

async function dismiss(done: (message: PushedMessage) => boolean, openCase?: string): Promise<void> {
  try {
    for (const { request } of await Notifications.getPresentedNotificationsAsync()) {
      const message = pushedMessage(request.content.data);
      const target = openCase ? pushTarget(request.content.data?.url) : null;
      const about = target?.pathname === '/support/[id]' && target.params.id === openCase;
      if (about || (message && done(message))) await Notifications.dismissNotificationAsync(request.identifier);
    }
  } catch {
    // They stay until the person takes them away.
  }
}

/** The app's own and the server's notifications about a private chat that was opened, answered or ended. */
async function dismissPrivate(chatId: string): Promise<void> {
  try {
    for (const { request } of await Notifications.getPresentedNotificationsAsync()) {
      const target = pushTarget(request.content.data?.url);
      if (target?.pathname === '/private/[id]' && target.params.id === chatId) await Notifications.dismissNotificationAsync(request.identifier);
    }
  } catch {
    // They stay until the person takes them away.
  }
}
