import type { ConversationSummaryResponse, CurrentUserResponse } from '@contracts';
import * as Notifications from 'expo-notifications';
import { AppState, Platform } from 'react-native';
import type { ApiClient } from './api/client';
import { ruentis } from './api/ruentis';
import { messageBanner, privateInviteBanner, privateMessageBanner, reminderBanner, supportBanner, type Banner, type Place } from './banners';
import { channelId, pushedMessage } from './notificationActions';
import { dismissNotices, serverLine } from './noticeServer';
import { pushTarget } from './push';
import type { Realtime } from './realtime/realtime';

/** What decides whether something is worth a banner. */
export interface BannerView {
  user: CurrentUserResponse;
  blocked: ReadonlySet<string>;
  list: readonly ConversationSummaryResponse[];
  /** The chat and the private chat on the screen; none of a server that is not open. */
  place: Place | null;
  openPrivate: string | null;
}

/** Shows what arrives from a server while the app is open. `view` gives null while the person wants no notifications. */
export function showBanners(server: string, api: ApiClient, realtime: Realtime, view: () => BannerView | null): () => void {
  const show = (make: (view: BannerView) => Banner | null) => {
    const now = AppState.currentState === 'active' ? view() : null;
    const banner = now && make(now);
    if (!banner) return;
    void Notifications.scheduleNotificationAsync({
      identifier: banner.id,
      content: {
        title: banner.title,
        ...serverLine(server),
        body: banner.body,
        data: { ...banner.data, address: server },
        sound: true,
        ...(banner.category ? { categoryIdentifier: banner.category } : {}),
      },
      trigger: Platform.OS === 'android' ? { channelId } : null,
    }).catch(() => undefined);
  };
  const offs = [
    realtime.onMessage((type, event) => type === 'MessageCreated' && show((v) => messageBanner(event, v.list, v.user, v.blocked, v.place))),
    realtime.onReminderDue((event) => show((v) => reminderBanner(event, v.user.preferences))),
    realtime.onPrivateChat((event) => {
      if (event.status !== 'invited') void dismissPrivate(server, event.chatId);
      else {
        void ruentis.privateChats(api).then(
          (chats) => show((v) => privateInviteBanner(chats.find((x) => x.id === event.chatId), v.user.preferences, v.openPrivate)),
          () => undefined,
        );
      }
    }),
    realtime.onPrivateMessage((event) => show((v) => privateMessageBanner(event, v.user, v.openPrivate))),
    realtime.onSupportAssigned((event) => show((v) => supportBanner(event, v.user.preferences, v.place))),
  ];
  return () => offs.forEach((off) => off());
}

/** Takes away the notifications of messages read here or on another device. */
export function dismissRead(server: string, list: readonly ConversationSummaryResponse[]): void {
  const read = new Map(list.map((c) => [c.id, c.lastReadSequence]));
  void dismissNotices(server, (data) => {
    const message = pushedMessage(data);
    return !!message && !message.threadRootId && (read.get(message.conversationId) ?? 0) >= message.sequence;
  });
}

/** The app's own and the server's notifications about a private chat that was opened, answered or ended. */
export const dismissPrivate = (server: string, chatId: string): Promise<void> =>
  dismissNotices(server, (data) => {
    const target = pushTarget((data as { url?: unknown } | null)?.url);
    return target?.pathname === '/private/[id]' && target.params.id === chatId;
  });
