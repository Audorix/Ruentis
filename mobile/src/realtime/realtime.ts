import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import type { ConversationEntryResponse, PrivateMessageResponse, ReactionChangedEvent } from '@contracts';

const nobody: ReadonlySet<string> = new Set();

export type RealtimeStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';
export type MessageEventType = 'MessageCreated' | 'MessageUpdated' | 'MessageDeleted';

export interface MessageEvent {
  eventId: string;
  conversationId: string;
  entry: ConversationEntryResponse;
  /** Phase 176: an assistant answers the conversation; show no notification. */
  silent?: boolean;
}

export interface ConversationUpdatedEvent {
  conversationId: string;
  change: string;
  lastSequence: number;
}

/** A reminder came due (web Phase 20). */
export interface ReminderDueEvent {
  conversationId: string;
  messageId: string;
  threadRootId: string | null;
  authorName: string | null;
  excerpt: string | null;
}

/** Your drafts, scheduled messages or reminders changed, here or on another device (web Phase 20). */
export interface PlanningEvent {
  kind: 'drafts' | 'scheduled' | 'reminders';
}

/** A support case was assigned to you, by routing or by somebody (web Phase 66). */
export interface SupportAssignedEvent {
  conversationId: string;
  organizationId: string;
  title: string | null;
  routed: boolean;
}

/** Phase 140: how far somebody received or read a conversation. */
export type ReceiptType = 'MessageDelivered' | 'MessageRead';
export interface ReceiptEvent {
  conversationId: string;
  userId: string;
  sequence: number;
}

/** Phase 144: a private chat was offered (invited), accepted (active) or ended; then forget everything of it. */
export interface PrivateChatEvent {
  chatId: string;
  status: 'invited' | 'active' | 'ended';
  reason: string | null;
}

/** A message of a private chat: keep it in memory only. */
export interface PrivateMessageEvent {
  chatId: string;
  message: PrivateMessageResponse;
}

export interface TypingEvent {
  conversationId: string;
  userId: string;
  isTyping: boolean;
  expiresAtUtc: string | null;
}

/** The subset of HubConnection used here, so tests can supply a fake. */
export type HubLike = Pick<HubConnection, 'start' | 'stop' | 'on' | 'invoke' | 'onreconnecting' | 'onreconnected' | 'onclose' | 'state'>;

/**
 * The `/hubs/chat` SignalR contract as the web app uses it. The platform's cookie store carries
 * the session on the negotiate request and the WebSocket. Native apps send no Origin header,
 * which the hub accepts. After a reconnect the screens reload what they show.
 */
export class Realtime {
  private hub: HubLike | null = null;
  private readonly joined = new Set<string>();
  private readonly seen = new Set<string>();
  private readonly messageListeners = new Set<(type: MessageEventType, event: MessageEvent) => void>();
  private readonly reactionListeners = new Set<(event: ReactionChangedEvent) => void>();
  private readonly conversationListeners = new Set<(event: ConversationUpdatedEvent) => void>();
  private readonly contactsListeners = new Set<() => void>();
  private readonly invitationsListeners = new Set<() => void>();
  private readonly reminderListeners = new Set<(event: ReminderDueEvent) => void>();
  private readonly planningListeners = new Set<(event: PlanningEvent) => void>();
  private readonly supportListeners = new Set<(event: SupportAssignedEvent) => void>();
  private readonly privateChatListeners = new Set<(event: PrivateChatEvent) => void>();
  private readonly privateMessageListeners = new Set<(event: PrivateMessageEvent) => void>();
  private readonly receiptListeners = new Set<(type: ReceiptType, event: ReceiptEvent) => void>();
  private readonly typingListeners = new Set<(event: TypingEvent) => void>();
  private readonly presenceListeners = new Set<() => void>();
  /** Who is online; a new set with every change. */
  online: ReadonlySet<string> = nobody;
  private readonly statusListeners = new Set<(status: RealtimeStatus) => void>();
  private readonly reconnectListeners = new Set<() => void>();
  private readonly lostListeners = new Set<() => void>();
  status: RealtimeStatus = 'disconnected';
  private paused = false;
  private held = false;
  private retry: { timer: ReturnType<typeof setTimeout>; attempt: number } | null = null;
  private lastTry = 0;

  constructor(
    private readonly baseUrl: string,
    private readonly factory: (url: string) => HubLike = (url) =>
      new HubConnectionBuilder()
        .withUrl(url, { withCredentials: true })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 20000, 30000])
        .configureLogging(LogLevel.Warning)
        .build(),
  ) {}

  onMessage(listener: (type: MessageEventType, event: MessageEvent) => void): () => void {
    this.messageListeners.add(listener);
    return () => this.messageListeners.delete(listener);
  }

  /** Reactions arrive with a version: the screens keep the highest one. */
  onReaction(listener: (event: ReactionChangedEvent) => void): () => void {
    this.reactionListeners.add(listener);
    return () => this.reactionListeners.delete(listener);
  }

  onConversationUpdated(listener: (event: ConversationUpdatedEvent) => void): () => void {
    this.conversationListeners.add(listener);
    return () => this.conversationListeners.delete(listener);
  }

  /** Phase 130: your contacts or contact requests changed. */
  onContactsChanged(listener: () => void): () => void {
    this.contactsListeners.add(listener);
    return () => this.contactsListeners.delete(listener);
  }

  /** Phase 136: the organization or guest invitations addressed to you changed. */
  onInvitationsChanged(listener: () => void): () => void {
    this.invitationsListeners.add(listener);
    return () => this.invitationsListeners.delete(listener);
  }

  onReminderDue(listener: (event: ReminderDueEvent) => void): () => void {
    this.reminderListeners.add(listener);
    return () => this.reminderListeners.delete(listener);
  }

  onPlanning(listener: (event: PlanningEvent) => void): () => void {
    this.planningListeners.add(listener);
    return () => this.planningListeners.delete(listener);
  }

  onSupportAssigned(listener: (event: SupportAssignedEvent) => void): () => void {
    this.supportListeners.add(listener);
    return () => this.supportListeners.delete(listener);
  }

  onPrivateChat(listener: (event: PrivateChatEvent) => void): () => void {
    this.privateChatListeners.add(listener);
    return () => void this.privateChatListeners.delete(listener);
  }

  onPrivateMessage(listener: (event: PrivateMessageEvent) => void): () => void {
    this.privateMessageListeners.add(listener);
    return () => this.privateMessageListeners.delete(listener);
  }

  onReceipt(listener: (type: ReceiptType, event: ReceiptEvent) => void): () => void {
    this.receiptListeners.add(listener);
    return () => this.receiptListeners.delete(listener);
  }

  /** Only for conversations joined with {@link join}. */
  onTyping(listener: (event: TypingEvent) => void): () => void {
    this.typingListeners.add(listener);
    return () => this.typingListeners.delete(listener);
  }

  /** {@link online} changed. */
  onPresence(listener: () => void): () => void {
    this.presenceListeners.add(listener);
    return () => this.presenceListeners.delete(listener);
  }

  onStatus(listener: (status: RealtimeStatus) => void): () => void {
    this.statusListeners.add(listener);
    return () => this.statusListeners.delete(listener);
  }

  onReconnected(listener: () => void): () => void {
    this.reconnectListeners.add(listener);
    return () => this.reconnectListeners.delete(listener);
  }

  /** The connection broke or could not be made: no network, a server that is down, or an ended session. */
  onLost(listener: () => void): () => void {
    this.lostListeners.add(listener);
    return () => this.lostListeners.delete(listener);
  }

  async start(): Promise<void> {
    if (this.hub || this.held) return;
    const hub = this.factory(`${this.baseUrl}/hubs/chat`);
    this.hub = hub;
    for (const type of ['MessageCreated', 'MessageUpdated', 'MessageDeleted'] as const) {
      hub.on(type, (event: MessageEvent) => {
        if (this.seen.has(event.eventId)) return;
        this.seen.add(event.eventId);
        if (this.seen.size > 2000) this.seen.clear();
        this.messageListeners.forEach((l) => l(type, event));
      });
    }
    hub.on('ReactionChanged', (event: ReactionChangedEvent) => this.reactionListeners.forEach((l) => l(event)));
    hub.on('ConversationUpdated', (event: ConversationUpdatedEvent) => this.conversationListeners.forEach((l) => l(event)));
    hub.on('ContactsChanged', () => this.contactsListeners.forEach((l) => l()));
    hub.on('InvitationsChanged', () => this.invitationsListeners.forEach((l) => l()));
    hub.on('ReminderDue', (event: ReminderDueEvent) => this.reminderListeners.forEach((l) => l(event)));
    hub.on('PlanningChanged', (event: PlanningEvent) => this.planningListeners.forEach((l) => l(event)));
    hub.on('SupportCaseAssigned', (event: SupportAssignedEvent) => this.supportListeners.forEach((l) => l(event)));
    hub.on('PrivateChatChanged', (event: PrivateChatEvent) => this.privateChatListeners.forEach((l) => l(event)));
    hub.on('PrivateMessageCreated', (event: PrivateMessageEvent) => this.privateMessageListeners.forEach((l) => l(event)));
    for (const type of ['MessageDelivered', 'MessageRead'] as const) {
      hub.on(type, (event: ReceiptEvent) => this.receiptListeners.forEach((l) => l(type, event)));
    }
    hub.on('TypingStatusChanged', (event: TypingEvent) => this.typingListeners.forEach((l) => l(event)));
    hub.on('UserPresenceChanged', ({ userId, status }: { userId: string; status: string }) => {
      if (this.online.has(userId) === (status === 'online')) return;
      const next = new Set(this.online);
      if (!next.delete(userId)) next.add(userId);
      this.setOnline(next);
    });
    hub.onreconnecting(() => {
      this.setStatus('reconnecting');
      this.lostListeners.forEach((l) => l());
    });
    hub.onreconnected(async () => {
      this.setStatus('connected');
      await this.rejoin();
      void this.loadPresence(hub);
      this.reconnectListeners.forEach((l) => l());
    });
    hub.onclose(() => {
      if (this.hub === hub) this.lost(hub, 0);
    });
    this.setStatus('connecting');
    await this.connect(hub, 0);
  }

  /** The server answered another call: tries again now rather than at the next turn. */
  retryNow(): void {
    if (!this.hub || !this.retry || Date.now() - this.lastTry < 5000) return;
    const { timer, attempt } = this.retry;
    clearTimeout(timer);
    void this.connect(this.hub, attempt);
  }

  /** Phase 133: an app opened without a connection keeps trying; the screens reload once it is there. */
  private async connect(hub: HubLike, attempt: number): Promise<void> {
    this.retry = null;
    this.lastTry = Date.now();
    try {
      await hub.start();
    } catch {
      if (this.hub === hub) this.lost(hub, attempt);
      return;
    }
    if (this.hub !== hub) return; // stopped meanwhile
    this.setStatus('connected');
    await this.rejoin();
    void this.loadPresence(hub);
    if (attempt > 0) this.reconnectListeners.forEach((l) => l());
  }

  private lost(hub: HubLike, attempt: number): void {
    const wait = [3000, 5000, 10000][Math.min(attempt, 2)]!;
    this.retry = { attempt: attempt + 1, timer: setTimeout(() => void this.connect(hub, attempt + 1), wait) };
    this.setStatus('disconnected');
    this.lostListeners.forEach((l) => l());
  }

  private stopRetrying(): void {
    if (this.retry) clearTimeout(this.retry.timer);
    this.retry = null;
  }

  async stop(): Promise<void> {
    const hub = this.hub;
    this.hub = null;
    this.stopRetrying();
    this.paused = false;
    this.joined.clear();
    if (hub) await hub.stop().catch(() => undefined);
    this.setStatus('disconnected');
  }

  /**
   * The app went to the background: the connection closes, so the server counts the person as
   * away and sends push notifications (Phase 74). Joined conversations are kept for {@link resume}.
   */
  async pause(): Promise<void> {
    if (!this.hub) return;
    const hub = this.hub;
    this.hub = null;
    this.stopRetrying();
    this.paused = true;
    await hub.stop().catch(() => undefined);
    this.setStatus('disconnected');
  }

  /** Back in the foreground: connects again, and the screens reload what they show. */
  async resume(): Promise<void> {
    if (!this.paused || this.held) return;
    this.paused = false;
    await this.start();
    if (this.status === 'connected') this.reconnectListeners.forEach((l) => l());
  }

  /** Phase 156: no connection while a two-step rule holds the person back; the server refuses it. */
  async hold(): Promise<void> {
    this.held = true;
    await this.pause();
  }

  /** The rule is met: connects, and the screens reload what they show. */
  async release(): Promise<void> {
    if (!this.held) return;
    this.held = false;
    this.paused = true;
    await this.resume();
  }

  async join(conversationId: string): Promise<void> {
    this.joined.add(conversationId);
    if (this.hub?.state === HubConnectionState.Connected) await this.hub.invoke('JoinConversation', conversationId).catch(() => undefined);
  }

  async leave(conversationId: string): Promise<void> {
    this.joined.delete(conversationId);
    if (this.hub?.state === HubConnectionState.Connected) await this.hub.invoke('LeaveConversation', conversationId).catch(() => undefined);
  }

  async sendTyping(conversationId: string, typing: boolean): Promise<void> {
    if (this.hub?.state === HubConnectionState.Connected) await this.hub.invoke('SendTypingStatus', conversationId, typing).catch(() => undefined);
  }

  private async loadPresence(hub: HubLike): Promise<void> {
    const people = await hub.invoke<{ userId: string; status: string }[]>('GetPresence').catch(() => null);
    if (people && this.hub === hub && this.status === 'connected') this.setOnline(new Set(people.filter((p) => p.status === 'online').map((p) => p.userId)));
  }

  private setOnline(online: ReadonlySet<string>): void {
    this.online = online;
    this.presenceListeners.forEach((l) => l());
  }

  private async rejoin(): Promise<void> {
    for (const id of this.joined) await this.hub?.invoke('JoinConversation', id).catch(() => undefined);
  }

  private setStatus(status: RealtimeStatus): void {
    this.status = status;
    // Without a connection nobody knows.
    if (status !== 'connected' && this.online.size > 0) this.setOnline(nobody);
    this.statusListeners.forEach((l) => l(status));
  }
}
