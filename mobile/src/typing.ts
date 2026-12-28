import type { TypingEvent } from './realtime/realtime';

/** Phase 140: who is writing, and until when that is believed (ms since epoch). */
export type Typing = Readonly<Record<string, number>>;

/**
 * The server says when somebody starts and when they stop, also when their phone goes silent. It does not repeat that they are
 * still writing, so the end in the event (a few seconds after the start) is not used. This is for an end that got lost.
 */
export const typingLastsMs = 120_000;
/** How often it is said again while writing goes on. */
export const typingRenewMs = 3000;

export function heardTyping(typing: Typing, event: TypingEvent, now: number): Typing {
  const { [event.userId]: _before, ...others } = typing;
  return event.isTyping ? { ...others, [event.userId]: now + typingLastsMs } : others;
}

export function stillTyping(typing: Typing, now: number): Typing {
  const entries = Object.entries(typing);
  const left = entries.filter(([, until]) => until > now);
  return left.length === entries.length ? typing : Object.fromEntries(left);
}

/** Says that you are writing: at once, then every few seconds while the text changes, and when it is empty or sent. */
export class TypingSignal {
  private last = 0;

  constructor(
    private readonly tell: (typing: boolean) => void,
    private readonly now: () => number = Date.now,
  ) {}

  changed(text: string): void {
    if (!text.trim()) return this.stop();
    if (this.now() - this.last < typingRenewMs) return;
    this.last = this.now();
    this.tell(true);
  }

  stop(): void {
    if (!this.last) return;
    this.last = 0;
    this.tell(false);
  }
}
