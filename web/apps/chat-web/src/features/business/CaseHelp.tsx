import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { SupportHelpAvailabilityResponse, SupportHelpKind, SupportHelpResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { useAuth } from '../auth/AuthContext';
import { errorMessage } from '../auth/errors';
import { receiverName } from '../organizations/aiApi';

const kinds: SupportHelpKind[] = ['summary', 'reply', 'handoff'];
const url = (conversationId: string) => `/api/v1/support/conversations/${encodeURIComponent(conversationId)}/help`;
/** The server gives up after 55 seconds. */
const timeoutMs = 75_000;

export interface CaseHelp {
  /** An owner allowed it, and this person may answer the case. */
  offered: boolean;
  busy: SupportHelpKind | null;
  error: unknown;
  /** Null when the person said no, or when it failed (then `error` says why). */
  draft: (kind: SupportHelpKind) => Promise<SupportHelpResponse | null>;
  dialog: ReactNode;
}

/** Phase 97: AI drafts a summary, a reply or a handoff note of a case when an agent asks. What becomes of the text is up to the agent. */
export function useCaseHelp(conversationId: string): CaseHelp {
  const { t, i18n } = useTranslation();
  const { user } = useAuth();
  const [confirm, dialog] = useConfirm();
  const [found, setFound] = useState<SupportHelpAvailabilityResponse | null>(null);
  const [busy, setBusy] = useState<SupportHelpKind | null>(null);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    let current = true;
    setFound(null);
    setError(null);
    // Without it, or without the right to answer, there is simply no help.
    getJson<SupportHelpAvailabilityResponse>(url(conversationId)).then(({ body }) => current && setFound(body ?? null), () => undefined);
    return () => {
      current = false;
    };
  }, [conversationId]);

  const draft = async (kind: SupportHelpKind) => {
    setError(null);
    const receiver = found?.receiver ? receiverName(found.receiver, t) : '';
    const key = `ruentis.supportHelp.receiver.${user?.id ?? ''}`;
    let known = false;
    try { known = localStorage.getItem(key) === receiver; } catch { /* it is asked every time */ }
    if (!known) {
      if (!(await confirm({ title: t('support.help.consentTitle'), text: t('support.help.consentText', { receiver }), confirmLabel: t('support.help.consent'), tone: 'primary' }))) return null;
      try { localStorage.setItem(key, receiver); } catch { /* it is asked again next time */ }
    }
    setBusy(kind);
    try {
      return (await sendJson<SupportHelpResponse>('POST', url(conversationId), { kind, language: i18n.language.split('-')[0] }, { timeoutMs }))!;
    } catch (reason) {
      setError(reason);
      return null;
    } finally {
      setBusy(null);
    }
  };

  return { offered: !!found?.receiver, busy, error, draft, dialog };
}

/** Above the field for replies and notes: what can be written, and the draft until it is used or closed. */
export function CaseHelpBar({ help, onUse }: { help: CaseHelp; onUse: (target: 'reply' | 'note', text: string) => void }) {
  const { t } = useTranslation();
  const [draft, setDraft] = useState<(SupportHelpResponse & { kind: SupportHelpKind }) | null>(null);
  const use = useRef<HTMLButtonElement>(null);
  useEffect(() => use.current?.focus(), [draft]);
  if (!help.offered) return null;
  const ask = async (kind: SupportHelpKind) => {
    const made = await help.draft(kind);
    if (made) setDraft({ ...made, kind });
  };
  return (
    <section className="cx-support-help" aria-label={t('support.help.title')}>
      <div className="cx-support-help-choices">
        <span className="cx-tag cx-bot-tag">{t('conversations.ai')}</span>
        {kinds.map((kind) => (
          <button key={kind} type="button" className="btn btn-sm btn-link p-0" disabled={help.busy !== null} onClick={() => void ask(kind)}>{t(`support.help.${kind}`)}</button>
        ))}
        {help.busy && <span className="cx-meta" role="status">{t('support.help.writing')}</span>}
      </div>
      {help.error !== null && <p className="cx-meta mb-0" role="alert">{errorMessage(help.error, t)}</p>}
      {draft && (
        <div className="cx-support-help-draft">
          <p className="cx-meta mb-1">
            <strong>{t(`support.help.${draft.kind}Done`)}</strong> {t(draft.kind === 'reply' ? 'support.help.checkReply' : 'support.help.check')}
            {draft.partial && ` ${t('support.help.partial')}`}
          </p>
          <div className="cx-support-help-text" tabIndex={0}>{draft.text}</div>
          <div className="cx-support-help-choices">
            <button ref={use} type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { onUse(draft.kind === 'reply' ? 'reply' : 'note', draft.text); setDraft(null); }}>
              {t(draft.kind === 'reply' ? 'support.help.putReply' : 'support.help.putNote')}
            </button>
            <button type="button" className="btn btn-sm btn-link" onClick={() => setDraft(null)}>{t('support.help.close')}</button>
          </div>
        </div>
      )}
    </section>
  );
}
