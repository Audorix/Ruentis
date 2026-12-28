import { useEffect, useMemo, useState } from 'react';
import type { ConversationDetailResponse } from '@contracts';
import { isHidden } from '@/blocking';
import { typingText } from '@/i18n';
import { useSession } from '@/session';
import { heardTyping, stillTyping, TypingSignal, type Typing } from '@/typing';

/** Phase 140: "Ana is typing…" for a conversation that was joined; null when nobody is. */
export function useTyping(conversationId: string, detail: ConversationDetailResponse | null): string | null {
  const { realtime, user, blocked } = useSession();
  const [typing, setTyping] = useState<Typing>({});
  const me = user?.id;

  useEffect(() => {
    if (!realtime) return;
    const offs = [
      realtime.onTyping((event) => {
        if (event.conversationId === conversationId && event.userId !== me) setTyping((current) => heardTyping(current, event, Date.now()));
      }),
      // The message is there: its author has finished.
      realtime.onMessage((type, { conversationId: id, entry }) => {
        const author = entry.actor?.id;
        if (type === 'MessageCreated' && id === conversationId && author) setTyping((current) => heardTyping(current, { conversationId, userId: author, isTyping: false, expiresAtUtc: null }, Date.now()));
      }),
      realtime.onLost(() => setTyping({})),
    ];
    return () => {
      offs.forEach((off) => off());
      setTyping({});
    };
  }, [realtime, conversationId, me]);

  const someone = Object.keys(typing).length > 0;
  useEffect(() => {
    if (!someone) return;
    const timer = setInterval(() => setTyping((current) => stillTyping(current, Date.now())), 1000);
    return () => clearInterval(timer);
  }, [someone]);

  const people = (detail?.participants ?? []).filter((p) => p.user.id in typing && !isHidden(blocked, detail?.conversation.type, p.user));
  return people.length > 0 ? typingText(people.map((p) => p.user.displayName)) : null;
}

/** Tells the others that you are writing. Not in threads: people outside the thread would look for the message. */
export function useTypingSignal(conversationId: string, off: boolean): TypingSignal | null {
  const { realtime } = useSession();
  const signal = useMemo(() => (realtime && !off ? new TypingSignal((typing) => void realtime.sendTyping(conversationId, typing)) : null), [realtime, conversationId, off]);
  useEffect(() => () => signal?.stop(), [signal]);
  return signal;
}
