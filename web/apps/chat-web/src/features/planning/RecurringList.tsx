import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { navigate } from '../../app/router';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { toPlainText } from '../../shared/richText';
import { errorMessage } from '../auth/errors';
import { place, useLive } from './PlanningLists';
import * as api from './recurringApi';
import { RepeatFields, describeSchedule, isComplete } from './RepeatFields';

/** Phase 174: your messages that repeat, below the scheduled ones. Shown only when there are any. */
export function RecurringList() {
  const { t, i18n } = useTranslation();
  const { items, error, setError, reload } = useLive(api.listRecurring, 'recurring');
  const [editing, setEditing] = useState<{ id: string; body: string; schedule: api.RecurrenceSchedule } | null>(null);
  const [history, setHistory] = useState<{ id: string; runs: api.RecurringRun[] } | null>(null);

  const act = async (action: () => Promise<unknown>) => {
    setError(null);
    try {
      await action();
      setEditing(null);
      reload();
    } catch (err) {
      setError(err);
    }
  };
  const reason = (code: string | null) => t(`errors.${code ?? 'send_failed'}`, { defaultValue: t('planning.failedUnknown') });
  const showHistory = (id: string) =>
    history?.id === id ? setHistory(null) : void api.listRecurringRuns(id).then((runs) => setHistory({ id, runs }), setError);

  if (!items?.length && error === null) return null;
  return (
    <section aria-labelledby="recurring-title" className="mt-4">
      <h2 id="recurring-title" className="cx-section-title">{t('planning.repeating.listTitle')}</h2>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <ul className="list-unstyled cx-mention-list mb-0">
        {items?.map((item) => (
          <li key={item.id} className="cx-planning-item">
            <div className="d-flex gap-2 align-items-baseline flex-wrap">
              <strong>{place(item.conversationType, item.conversationTitle, t)}</strong>
              {item.status === 'paused'
                ? <span className="badge text-bg-secondary">{t('planning.repeating.paused')}</span>
                : <span className="cx-meta">{t('planning.repeating.next', { time: formatDateTime(item.nextRunAtUtc!, i18n.language) })}</span>}
            </div>
            {editing?.id === item.id ? (
              <form className="mt-2" onSubmit={(e) => { e.preventDefault(); void act(() => api.updateRecurring(item.id, editing.body, editing.schedule)); }}>
                <label className="visually-hidden" htmlFor={`recurring-body-${item.id}`}>{t('messages.compose')}</label>
                <textarea id={`recurring-body-${item.id}`} className="form-control mb-2" rows={2} value={editing.body} onChange={(e) => setEditing({ ...editing, body: e.target.value })} />
                <RepeatFields id={`recurring-${item.id}`} value={editing.schedule} onChange={(schedule) => setEditing({ ...editing, schedule })} />
                <div className="d-flex gap-2">
                  <button type="submit" className="btn btn-sm btn-primary" disabled={!editing.body.trim() || !isComplete(editing.schedule)}>{t('messages.save')}</button>
                  <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing(null)}>{t('conversations.cancel')}</button>
                </div>
              </form>
            ) : (
              <>
                <p className="cx-mention-text mb-1">{toPlainText(item.body)}</p>
                <p className="cx-meta mb-1">{describeSchedule(item.schedule, t)}</p>
                {item.pauseCode && <p className="text-danger small mb-1">{t('planning.repeating.pausedBecause', { reason: reason(item.pauseCode) })}</p>}
                {!item.pauseCode && item.lastRun?.outcome === 'failed' && <p className="text-danger small mb-1">{t('planning.repeating.lastFailed', { reason: reason(item.lastRun.code) })}</p>}
                <div className="d-flex flex-wrap gap-3">
                  <button type="button" className="btn btn-sm btn-link p-0" onClick={() => setEditing({ id: item.id, body: item.body, schedule: item.schedule })}>{t('messages.edit')}</button>
                  <button type="button" className="btn btn-sm btn-link p-0" onClick={() => void act(() => (item.status === 'paused' ? api.resumeRecurring(item.id) : api.pauseRecurring(item.id)))}>
                    {t(item.status === 'paused' ? 'planning.repeating.resume' : 'planning.repeating.pause')}
                  </button>
                  <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={history?.id === item.id} onClick={() => showHistory(item.id)}>{t('planning.repeating.history')}</button>
                  <button type="button" className="btn btn-sm btn-link p-0" onClick={() => navigate(`/conversations?id=${encodeURIComponent(item.conversationId)}`)}>{t('planning.openConversation')}</button>
                  <button type="button" className="btn btn-sm btn-link p-0 text-danger" onClick={() => void act(() => api.deleteRecurring(item.id))}>{t('planning.repeating.delete')}</button>
                </div>
                {history?.id === item.id && (
                  <ul className="list-unstyled small mt-2 mb-0">
                    {history.runs.length === 0 && <li className="cx-muted">{t('planning.repeating.noHistory')}</li>}
                    {history.runs.map((run) => (
                      <li key={run.finishedAtUtc}>
                        {formatDateTime(run.dueAtUtc, i18n.language)} · {t(`planning.repeating.outcomes.${run.outcome}`)}
                        {run.outcome === 'failed' && `: ${reason(run.code)}`}
                      </li>
                    ))}
                  </ul>
                )}
              </>
            )}
          </li>
        ))}
      </ul>
    </section>
  );
}
