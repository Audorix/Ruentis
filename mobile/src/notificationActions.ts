import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';
import { acting, type Acting } from './accounts';
import { ruentis } from './api/ruentis';
import { t } from './i18n';
import { noticeServer } from './noticeServer';

/**
 * The buttons on a message notification (Phase 138): answer, and mark as read. On Android they work
 * without opening the app. On iPhones they open it: the system may stop an app in the background
 * before the answer is sent, and it would be lost without a word.
 */

/** The server names it in its push notifications (NativePush.cs). */
export const messageCategory = 'message';
const replyAction = 'reply';
const readAction = 'read';
export const channelId = 'messages';

export async function setUpActions(): Promise<void> {
  const options = { opensAppToForeground: Platform.OS === 'ios' };
  await Notifications.setNotificationCategoryAsync(messageCategory, [
    { identifier: replyAction, buttonTitle: t.reply, textInput: { submitButtonTitle: t.send, placeholder: t.messagePlaceholder }, options },
    { identifier: readAction, buttonTitle: t.markRead, options },
  ]);
}

/** The message a notification is about. */
export interface PushedMessage {
  conversationId: string;
  sequence: number;
  /** Set for a reply that is only in its thread. */
  threadRootId: string | null;
}

/** Reads a notification's data; Android delivers every value as text. */
export function pushedMessage(data: unknown): PushedMessage | null {
  if (!data || typeof data !== 'object') return null;
  const { conversationId, sequence, threadRootId } = data as Record<string, unknown>;
  const number = Number(sequence);
  if (typeof conversationId !== 'string' || !conversationId || !Number.isSafeInteger(number) || number <= 0) return null;
  return { conversationId, sequence: number, threadRootId: typeof threadRootId === 'string' && threadRootId ? threadRootId : null };
}

type Response = Pick<Notifications.NotificationResponse, 'actionIdentifier' | 'notification' | 'userText'>;

export const isAction = (response: Pick<Response, 'actionIdentifier'>) => response.actionIdentifier === replyAction || response.actionIdentifier === readAction;

/** What a notification carries. In the background task, Android has it as text for those the app showed itself. */
function dataOf(content: Notifications.NotificationContent): unknown {
  const text = (content as { dataString?: unknown }).dataString;
  if (content.data || typeof text !== 'string') return content.data;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

const handled = new Set<string>();

/**
 * Does what a button says. The same press can arrive twice (as an event and as a task), so it is
 * done once; an answer also has the same client message id each time, which the server stores once.
 */
export async function answerNotification(response: Response, who: (server: string | null) => Promise<Acting | null> = (server) => (server ? acting(server) : Promise.resolve(null))): Promise<void> {
  const { request, date } = response.notification;
  const data = dataOf(request.content);
  const message = pushedMessage(data);
  if (!isAction(response) || !message) return;
  const key = `${request.identifier}|${date}|${response.actionIdentifier}`;
  if (handled.has(key)) return;
  handled.add(key);

  const { conversationId, sequence, threadRootId } = message;
  const reply = response.actionIdentifier === replyAction ? (response.userText ?? '').trim() : null;
  if (reply === '') return;
  const session = await who(await noticeServer(data));
  if (!session) {
    await tell(response, t.replySignedOut);
    return;
  }
  if (reply !== null) {
    const clientMessageId = `push-${conversationId}-${date}`;
    await session.outbox.send(conversationId, { clientMessageId, body: reply, replyToId: null, attachmentIds: [], mentionUserIds: [], threadRootId, alsoInConversation: false });
    const waiting = session.store.outbox(conversationId).find((m) => m.clientMessageId === clientMessageId);
    if (waiting) {
      // Kept with the other unsent messages: the app shows it, and sends it when it can.
      await tell(response, waiting.permanent ? t.replyRefused : t.replyWaiting);
      return;
    }
  }
  await Notifications.dismissNotificationAsync(request.identifier).catch(() => undefined);
  const { api } = session;
  await (threadRootId ? ruentis.markThreadRead(api, conversationId, threadRootId, sequence) : ruentis.markRead(api, conversationId, sequence)).catch(() => undefined);
}

/** Takes the notification's place, so the person learns that their answer did not go out. It goes away like the message's own. */
async function tell(response: Response, body: string): Promise<void> {
  const { identifier, content } = response.notification.request;
  await Notifications.scheduleNotificationAsync({
    identifier,
    content: { title: content.title, ...(content.subtitle ? { subtitle: content.subtitle } : {}), body, data: { ...(dataOf(content) as Record<string, unknown> | null), notice: true } },
    trigger: Platform.OS === 'android' ? { channelId } : null,
  }).catch(() => undefined);
}
