import { useCallback, useEffect, useRef, useState } from 'react';
import type { SupportConversationResponse } from '@contracts';
import type { ApiClient } from '@/api/client';
import { errorText } from '@/i18n';
import { useSession } from '@/session';

/**
 * Changes to a case, one at a time. The answer is the case as it is now; when the server refuses,
 * `reload` shows who was faster, and the reason stays visible.
 */
export function useCaseChange(setCase: (next: SupportConversationResponse) => void, reload: () => Promise<unknown>, setError: (message: string | null) => void) {
  const { api } = useSession();
  const [busy, setBusy] = useState(false);
  const working = useRef(false);
  const change = useCallback(
    async (action: (client: ApiClient) => Promise<SupportConversationResponse>): Promise<boolean> => {
      if (!api || working.current) return false;
      working.current = true;
      setBusy(true);
      setError(null);
      try {
        setCase(await action(api));
        void reload();
        return true;
      } catch (err) {
        await reload();
        setError(errorText(err));
        return false;
      } finally {
        working.current = false;
        setBusy(false);
      }
    },
    [api, setCase, reload, setError],
  );
  return { busy, change };
}

/** Runs `reload` shortly after somebody changed the case, wrote in it, or the connection came back. */
export function useCaseEvents(id: string, reload: () => Promise<unknown>) {
  const { realtime } = useSession();
  useEffect(() => {
    if (!realtime) return;
    let timer: ReturnType<typeof setTimeout> | null = null;
    const soon = () => {
      timer ??= setTimeout(() => {
        timer = null;
        void reload();
      }, 300);
    };
    const offs = [
      realtime.onConversationUpdated((event) => {
        if (event.conversationId === id && event.change !== 'read') soon();
      }),
      realtime.onReconnected(soon),
    ];
    return () => {
      offs.forEach((off) => off());
      if (timer) clearTimeout(timer);
    };
  }, [realtime, id, reload]);
}
