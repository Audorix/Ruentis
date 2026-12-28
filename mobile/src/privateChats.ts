import type { PrivateChatResponse, PrivateMessageResponse } from '@contracts';

/**
 * Temporary private chats (Phase 144). The server keeps them only in its memory, and the app only on
 * the open screen: nothing of them may go to the phone's storage except files while the chat is open.
 */

/** Each message once, in the server's order. */
export function withMessages(list: readonly PrivateMessageResponse[], added: readonly PrivateMessageResponse[]): PrivateMessageResponse[] {
  const all = new Map(list.map((m) => [m.id, m]));
  for (const message of added) all.set(message.id, message);
  return [...all.values()].sort((a, b) => a.sequence - b.sequence);
}

export const invitationsIn = (chats: readonly PrivateChatResponse[]) => chats.filter((c) => c.status === 'invited' && !c.isInitiator);

/**
 * One message being sent. As long as it stays the same it keeps its id, so that sending it again after
 * a lost answer does not send it twice.
 */
export class PendingMessage {
  private current: { key: string; id: string } | null = null;

  constructor(private readonly newId: () => string) {}

  idFor(body: string, attachmentIds: readonly string[]): string {
    const key = JSON.stringify([body, ...attachmentIds]);
    if (this.current?.key !== key) this.current = { key, id: this.newId() };
    return this.current.id;
  }

  /** The server has it, though its answer may never have come. */
  arrived(messages: readonly PrivateMessageResponse[], me: string): boolean {
    const id = this.current?.id;
    if (!id || !messages.some((m) => m.authorId === me && m.clientMessageId === id)) return false;
    this.current = null;
    return true;
  }
}

/** The private chat a screen shows. */
export const privateChatAt = (pathname: string): string | null => /^\/private\/([^/]+)\/?$/.exec(pathname)?.[1]?.replace(/^new$/, '') || null;
