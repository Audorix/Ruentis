import { useCallback, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TranscriptionAvailability } from '../../shared/api/contracts';
import { getJson } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { useAuth } from '../auth/AuthContext';
import { receiverName } from '../organizations/aiApi';

/** Phase 92: recordings as text, on request and for everybody who can read the message. What is shown under them is in VoiceText. */

export interface Transcription {
  /** People can ask here. Known after the first recording has come into view. */
  available: boolean;
  /** Also for videos and long recordings (Phase 93). */
  recordings: boolean;
  /** Phase 94: this person may correct and approve the texts of everybody's recordings here. */
  canCorrect: boolean;
  userId: string | undefined;
  /** Asks the server once for each conversation, or again. */
  check: (again?: boolean) => void;
  /** Asks the person first when recordings go to a receiver they have not agreed to yet. */
  accept: () => Promise<boolean>;
  dialog: ReactNode;
}

export function useTranscription(conversationId: string): Transcription {
  const { t } = useTranslation();
  const { user } = useAuth();
  const [confirm, dialog] = useConfirm();
  const [found, setFound] = useState<{ conversationId: string; value: TranscriptionAvailability } | null>(null);
  const asked = useRef<string | null>(null);
  const check = useCallback((again = false) => {
    if (!again && asked.current === conversationId) return;
    asked.current = conversationId;
    getJson<TranscriptionAvailability>(`/api/v1/conversations/${encodeURIComponent(conversationId)}/transcription`).then(
      ({ body }) => setFound(body ? { conversationId, value: body } : null),
      () => setFound(null),
    );
  }, [conversationId]);

  const state = found?.conversationId === conversationId ? found.value : null;
  const receiver = state?.receiver ? receiverName(state.receiver, t) : '';
  const key = `chatx.transcription.receiver.${user?.id ?? ''}`;
  const accept = useCallback(async () => {
    try {
      if (localStorage.getItem(key) === receiver) return true;
    } catch { /* it is asked every time */ }
    const yes = await confirm({ title: t('transcript.consentTitle'), text: t('transcript.consentText', { receiver }), confirmLabel: t('transcript.action'), tone: 'primary' });
    if (yes) {
      try { localStorage.setItem(key, receiver); } catch { /* it is asked again next time */ }
    }
    return yes;
  }, [confirm, key, receiver, t]);
  const recordings = state?.recordings === true;
  const available = state?.available === true || recordings;
  const canCorrect = state?.canCorrect === true;
  const userId = user?.id;
  return useMemo(() => ({ available, recordings, canCorrect, userId, check, accept, dialog }), [accept, available, canCorrect, check, dialog, recordings, userId]);
}
