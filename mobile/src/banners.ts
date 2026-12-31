import type { ConversationSummaryResponse, CurrentUserResponse, PrivateChatResponse } from '@contracts';
import { toPlainText } from '@shared/messageFormat';
import { isQuietNow, wantsNotification } from '@shared/notificationRules';
import { bannerText, fill, privateTexts, t } from './i18n';
import { messageCategory, type PushedMessage } from './notificationActions';
import type { MessageEvent, PrivateMessageEvent, ReminderDueEvent, SupportAssignedEvent } from './realtime/realtime';

/**
 * Notifications the app shows itself while it is open (Phase 138): the server sends none then. They
 * say the same as the server's (Notifications.cs) and follow the same rules.
 */
export interface Banner {
  /** One per conversation: a newer one takes its place, also of the server's. */
  id: string;
  title: string;
  body: string;
  data: { url: string; banner: true } & Partial<PushedMessage>;
  category?: string;
}

/** Where the person is in the app. */
export interface Place {
  conversationId: string;
  /** The first message of the open thread. */
  threadRootId: string | null;
}

/** The conversation, support case or thread a screen shows; details, pins and the like show no messages. */
export function placeOf(pathname: string): Place | null {
  const match = /^\/conversations\/([^/]+)(?:\/thread\/([^/]+))?\/?$/.exec(pathname) ?? /^\/support\/([^/]+)\/?$/.exec(pathname);
  return match ? { conversationId: match[1]!, threadRootId: match[2] ?? null } : null;
}

export const isAt = (place: Place | null, message: Pick<PushedMessage, 'conversationId' | 'threadRootId'>) =>
  !!place && place.conversationId === message.conversationId && place.threadRootId === message.threadRootId;

type Preferences = CurrentUserResponse['preferences'];
const quiet = (preferences: Preferences, now?: Date) => isQuietNow(preferences.quietHours, now);

export function messageBanner(
  event: MessageEvent,
  conversations: readonly ConversationSummaryResponse[],
  me: Pick<CurrentUserResponse, 'id' | 'preferences'>,
  blocked: ReadonlySet<string>,
  place: Place | null,
  now?: Date,
): Banner | null {
  const { conversationId, entry } = event;
  const conversation = conversations.find((c) => c.id === conversationId);
  if (event.silent || quiet(me.preferences, now) || !wantsNotification(entry, conversation, me.id, blocked)) return null;
  const threadRootId = entry.threadRootId && !entry.shownInConversation ? entry.threadRootId : null;
  if (isAt(place, { conversationId, threadRootId })) return null;
  const author = entry.actor?.displayName ?? bannerText('someone');
  const group = conversation && conversation.type !== 'direct' ? conversation.title : null;
  const text = toPlainText(entry.body).replace(/\s+/g, ' ').trim().slice(0, 200);
  const body =
    me.preferences.notificationPreviews === false ? t.newMessageFrom(author) : !text ? t.sentFile(author) : group ? `${author}: ${text}` : text;
  return {
    id: conversationId,
    title: group || author,
    body,
    data: { url: `/conversations?id=${conversationId}`, banner: true, conversationId, sequence: entry.sequence, ...(threadRootId ? { threadRootId } : {}) },
    category: messageCategory,
  };
}

export function reminderBanner(event: ReminderDueEvent, preferences: Preferences, now?: Date): Banner | null {
  if (quiet(preferences, now)) return null;
  const name = event.authorName ?? bannerText('someone');
  return {
    id: `reminder-${event.messageId}`,
    title: bannerText('reminderTitle'),
    body: event.excerpt && preferences.notificationPreviews !== false ? `${name}: ${event.excerpt}` : bannerText('reminderFrom', { name }),
    data: { url: `/conversations?id=${event.conversationId}&message=${event.messageId}${event.threadRootId ? `&thread=${event.threadRootId}` : ''}`, banner: true },
  };
}

export function supportBanner(event: SupportAssignedEvent, preferences: Preferences, place: Place | null, now?: Date): Banner | null {
  if (preferences.supportAssignmentAlerts === false || quiet(preferences, now) || isAt(place, { conversationId: event.conversationId, threadRootId: null })) return null;
  return {
    id: `support-${event.conversationId}`,
    title: bannerText(event.routed ? 'supportRouted' : 'supportAssigned'),
    body: event.title || bannerText('websiteChat'),
    data: { url: `/support?org=${event.organizationId}&id=${event.conversationId}`, banner: true },
  };
}

/** Phase 144: one per private chat, which the end of the chat takes away. `open` is the one on the screen. */
const privateBanner = (chatId: string, title: string, body: string): Banner => ({ id: `private-${chatId}`, title, body, data: { url: `/private?id=${chatId}`, banner: true } });

export function privateInviteBanner(chat: PrivateChatResponse | undefined, preferences: Preferences, open: string | null, now?: Date): Banner | null {
  // Your own invitation is announced to this phone too.
  if (!chat || chat.isInitiator || chat.status !== 'invited' || chat.id === open || quiet(preferences, now)) return null;
  return privateBanner(chat.id, bannerText('privateInvite'), fill(privateTexts.inviteToast, { name: chat.counterpart?.displayName ?? bannerText('someone') }));
}

/** Never says what was written. */
export function privateMessageBanner({ chatId, message }: PrivateMessageEvent, me: Pick<CurrentUserResponse, 'id' | 'preferences'>, open: string | null, now?: Date): Banner | null {
  if (message.authorId === me.id || chatId === open || quiet(me.preferences, now)) return null;
  return privateBanner(chatId, bannerText('privateFrom', { name: message.author?.displayName ?? bannerText('someone') }), bannerText('privateHidden'));
}
