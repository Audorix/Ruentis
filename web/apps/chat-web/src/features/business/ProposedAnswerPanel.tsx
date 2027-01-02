import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ProposedAnswer, ProposedAnswers } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';
import { errorMessage } from '../auth/errors';
import { useRealtime } from '../realtime/RealtimeContext';
import { AnswerSources } from './CaseHelp';

const url = (conversationId: string) => `/api/v1/support/conversations/${encodeURIComponent(conversationId)}/proposal`;

/** Phase 101: what the AI assistant would answer, below the conversation. Nothing goes to the customer until somebody of the team sends it from here. */
export function ProposedAnswerPanel({ conversationId, onShown, onSent }: { conversationId: string; onShown?: () => void; onSent: () => void }) {
  const { t } = useTranslation();
  const { client } = useRealtime();
  const [answer, setAnswer] = useState<ProposedAnswer | null>(null);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(async () => {
    const next = (await getJson<ProposedAnswers>(url(conversationId))).body?.answer ?? null;
    // What somebody has begun to change stays, unless there is another answer now.
    setAnswer((current) => {
      if (current?.id === next?.id) return current;
      setText(next?.text ?? '');
      return next;
    });
  }, [conversationId]);

  useEffect(() => {
    load().catch(() => undefined); // Without the right to answer, there is nothing to show.
    if (!client) return;
    const again = () => void load().catch(() => undefined);
    const off = [client.onConversationUpdated((event) => event.conversationId === conversationId && again()), client.onReconnected(again)];
    return () => off.forEach((f) => f());
  }, [client, conversationId, load]);

  const shown = answer?.id;
  useEffect(() => {
    if (shown) onShown?.();
  }, [shown, onShown]);

  if (!answer) return error === null ? null : <p className="cx-meta mb-0" role="alert">{errorMessage(error, t)}</p>;

  const run = async (action: () => Promise<unknown>, sent: boolean) => {
    setBusy(true);
    setError(null);
    try {
      await action();
      if (sent) onSent();
    } catch (reason) {
      setError(reason);
    } finally {
      await load().catch(() => undefined);
      setBusy(false);
    }
  };
  const send = () => void run(() => sendJson('POST', `${url(conversationId)}/${answer.id}/approve`, { text: text.trim() }), true);

  return (
    <section className="cx-support-help cx-support-proposal" aria-label={t('support.proposal.title')}>
      <p className="cx-meta mb-1">
        <span className="cx-tag cx-bot-tag">{t('conversations.ai')}</span> <strong>{t('support.proposal.title')}</strong> {t(answer.text ? 'support.proposal.check' : 'support.proposal.none')}
      </p>
      {answer.text && (
        <textarea className="form-control" rows={4} maxLength={4000} aria-label={t('support.proposal.text')} value={text} onChange={(e) => setText(e.target.value)} />
      )}
      {answer.missing && <p className="cx-meta mb-1">{t('support.help.missing', { text: answer.missing })}</p>}
      <AnswerSources sources={answer.sources} />
      {error !== null && <p className="cx-meta mb-0" role="alert">{errorMessage(error, t)}</p>}
      <div className="cx-support-help-choices">
        {answer.text && <button type="button" className="btn btn-sm btn-primary" disabled={busy || !text.trim()} onClick={send}>{t(busy ? 'support.proposal.waiting' : 'support.proposal.send')}</button>}
        <button type="button" className="btn btn-sm btn-link" disabled={busy} onClick={() => void run(() => sendJson('DELETE', `${url(conversationId)}/${answer.id}`), false)}>{t('support.proposal.discard')}</button>
      </div>
    </section>
  );
}
