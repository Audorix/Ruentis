import type { ConversationDetailResponse, ConversationEntryResponse, ConversationParticipantResponse, ConversationSummaryResponse } from '@contracts';
import type { ApiClient } from './api/client';
import { ruentis } from './api/ruentis';
import type { OfflineCopy } from './offline';
import type { MessageEvent, Realtime, ReceiptEvent, ReceiptType } from './realtime/realtime';

/** Phase 140: how far a message of yours got, as on the web. `of` is null in a chat of two. */
export interface Receipt {
  state: 'sent' | 'delivered' | 'read';
  count: number;
  of: number | null;
}

export function receiptOf(
  entry: Pick<ConversationEntryResponse, 'sequence'>,
  participants: readonly ConversationParticipantResponse[],
  userId: string,
  type: ConversationSummaryResponse['type'],
): Receipt {
  // Phase 170: a group counts people; a bot is not one.
  const others = participants.filter((p) => p.user.id !== userId && (type === 'direct' || !p.user.bot));
  const read = others.filter((p) => p.lastReadSequence >= entry.sequence).length;
  const delivered = others.filter((p) => p.lastDeliveredSequence >= entry.sequence).length;
  const of = others.length <= 1 && type !== 'group' ? null : others.length;
  if (read > 0) return { state: 'read', count: read, of };
  if (delivered > 0) return { state: 'delivered', count: delivered, of };
  return { state: 'sent', count: 0, of };
}

/** Puts a receipt on its person. They only move forward: events may arrive late or twice. */
export function withReceipt(detail: ConversationDetailResponse, type: ReceiptType, event: ReceiptEvent): ConversationDetailResponse {
  const person = detail.participants.find((p) => p.user.id === event.userId);
  if (!person) return detail;
  const read = type === 'MessageRead' ? Math.max(person.lastReadSequence, event.sequence) : person.lastReadSequence;
  const delivered = Math.max(person.lastDeliveredSequence, event.sequence);
  if (read === person.lastReadSequence && delivered === person.lastDeliveredSequence) return detail;
  return { ...detail, participants: detail.participants.map((p) => (p === person ? { ...p, lastReadSequence: read, lastDeliveredSequence: delivered } : p)) };
}

/**
 * Tells the server which messages of others reached this phone (ADR-023): those that arrive live, and
 * those the chat list shows after the app was closed. One call at a time, and per conversation only the newest.
 */
export class Deliveries {
  private readonly told = new Map<string, number>();
  private readonly waiting = new Map<string, number>();
  private timer: ReturnType<typeof setTimeout> | null = null;
  private stopped = false;

  constructor(
    private readonly tell: (conversationId: string, sequence: number) => Promise<unknown>,
    private readonly userId: string,
    private readonly waitMs = 500,
  ) {}

  arrived(event: Pick<MessageEvent, 'conversationId' | 'entry'>): void {
    if (event.entry.actor?.id !== this.userId) this.add(event.conversationId, event.entry.sequence);
  }

  /** The newest unread chats; reading the others will say so too. */
  listed(list: readonly Pick<ConversationSummaryResponse, 'id' | 'lastSequence' | 'lastReadSequence' | 'unreadCount'>[]): void {
    for (const c of list.filter((c) => c.unreadCount > 0).slice(0, 30)) this.add(c.id, c.lastSequence);
  }

  stop(): void {
    this.stopped = true;
    if (this.timer) clearTimeout(this.timer);
  }

  private add(conversationId: string, sequence: number): void {
    if (sequence <= Math.max(this.told.get(conversationId) ?? 0, this.waiting.get(conversationId) ?? 0)) return;
    this.waiting.set(conversationId, sequence);
    this.schedule();
  }

  private schedule(): void {
    if (!this.timer && !this.stopped) this.timer = setTimeout(() => void this.run(), this.waitMs);
  }

  private async run(): Promise<void> {
    for (let next = first(this.waiting); next && !this.stopped; next = first(this.waiting)) {
      const [conversationId, sequence] = next;
      this.waiting.delete(conversationId);
      const before = this.told.get(conversationId) ?? 0;
      this.told.set(conversationId, sequence);
      // Not told: with the next message, or when the list is loaded again.
      await this.tell(conversationId, sequence).catch(() => this.told.set(conversationId, before));
    }
    this.timer = null;
  }
}

/** Phase 140: the authors see that their messages reached this phone. */
export function trackDeliveries(api: ApiClient, realtime: Realtime, copy: OfflineCopy, userId: string): () => void {
  const deliveries = new Deliveries((id, sequence) => ruentis.markDelivered(api, id, sequence), userId);
  const offs = [realtime.onMessage((type, event) => type === 'MessageCreated' && deliveries.arrived(event)), copy.onList((list) => deliveries.listed(list))];
  return () => {
    offs.forEach((off) => off());
    deliveries.stop();
  };
}

const first = (map: ReadonlyMap<string, number>) => map.entries().next().value;
