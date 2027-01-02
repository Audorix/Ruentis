import { useCallback, useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { SupportReport, SupportReports, SupportTopic } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import { receiverName } from '../organizations/aiApi';
import * as api from './businessApi';

const pollMs = 3000;

/** Phase 100: what the cases this person can see are about, when they ask. Topics become tags only by a click. */
export function SupportTopics({ organizationId, onOpen }: { organizationId: string; onOpen: (conversationId: string, caseNumber: number | null) => void }) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const [state, setState] = useState<SupportReports | null>(null);
  const [open, setOpen] = useState(false);
  const [days, setDays] = useState(30);
  const [busy, setBusy] = useState(false);
  const [tagged, setTagged] = useState<number | null>(null);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(() => api.getSupportReport(organizationId).then(setState), [organizationId]);
  useEffect(() => {
    load().catch(() => undefined); // Not in support here: nothing to show.
  }, [load, open]);

  const report = state?.report;
  const running = report?.state === 'running';
  useEffect(() => {
    if (!running || !open) return;
    const timer = window.setInterval(() => void load().catch(() => undefined), pollMs);
    return () => window.clearInterval(timer);
  }, [running, open, load]);

  // Switched off by the owners: then there is only an earlier report to read.
  if (!state || (!report && state.reason === 'ai_off')) return null;

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    setTagged(null);
    try {
      await action();
      await load();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cx-support-agents cx-support-topics">
      <details className="cx-support-agents-panel" open={open} onToggle={(event) => setOpen(event.currentTarget.open)}>
        <summary>{t('support.topics.button')}</summary>
        {open && (
          <div className="cx-support-agents-list" role="region" aria-label={t('support.topics.title')}>
            <p className="cx-muted small">{t('support.topics.hint')}</p>
            {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
            {running ? (
              <div className="d-flex flex-wrap align-items-center gap-3">
                <span role="status">{t('support.topics.running', { sorted: report.sorted, total: report.total })}</span>
                <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={() => void run(() => api.deleteSupportReport(organizationId))}>{t('support.topics.stop')}</button>
              </div>
            ) : state.reason ? (
              <p>{t(`errors.${state.reason}`)}</p>
            ) : (
              <>
                <div className="d-flex flex-wrap align-items-end gap-2">
                  <div>
                    <label className="form-label small mb-1" htmlFor={`${id}-days`}>{t('support.topics.period')}</label>
                    <select id={`${id}-days`} className="form-select form-select-sm" value={days} onChange={(event) => setDays(Number(event.target.value))}>
                      {[7, 30, 90].map((count) => <option key={count} value={count}>{t('support.topics.days', { count })}</option>)}
                    </select>
                  </div>
                  <button type="button" className="btn btn-sm btn-primary" disabled={busy}
                    onClick={() => void run(() => api.startSupportReport(organizationId, days, i18n.language.split('-')[0]!))}>{t(report ? 'support.topics.again' : 'support.topics.start')}</button>
                </div>
                {state.receiver && <p className="cx-muted small mt-2">{t('support.topics.sends', { receiver: receiverName(state.receiver, t) })}</p>}
              </>
            )}
            {tagged !== null && <p role="status">{t('support.topics.tagged', { count: tagged })}</p>}
            {report && !running && (
              <Result report={report} canTag={state.canTag} busy={busy} onOpen={(id, number) => { setOpen(false); onOpen(id, number); }}
                onTag={(topic) => void run(async () => setTagged(await api.tagSupportTopic(organizationId, topic)))}
                onDelete={() => void run(() => api.deleteSupportReport(organizationId))} />
            )}
          </div>
        )}
      </details>
    </div>
  );
}

function Result({ report, canTag, busy, onOpen, onTag, onDelete }: {
  report: SupportReport; canTag: boolean; busy: boolean; onOpen: (conversationId: string, caseNumber: number | null) => void; onTag: (topic: string) => void; onDelete: () => void;
}) {
  const { t, i18n } = useTranslation();
  return (
    <section className="mt-3">
      <strong>{t('support.topics.summary', { count: report.cases })}</strong>
      {report.before !== null && <span className="cx-muted"> · {t('support.topics.before', { count: report.before })}</span>}
      <p className="cx-muted small mb-2">{t('support.topics.of', { days: report.days, date: formatDateTime(report.startedAtUtc, i18n.language) })}</p>
      {report.state === 'stopped' && <FormAlert tone="info">{t('support.topics.stopped') + (report.error ? ` ${t(`errors.${report.error}`, { defaultValue: t('errors.unexpected') })}` : '')}</FormAlert>}
      {report.partial && <p className="small">{t('support.topics.partial')}</p>}
      <ul className="list-unstyled cx-support-topics-list mb-2">
        {report.topics.map((topic) => <Topic key={topic.topic} topic={topic} canTag={canTag} busy={busy} onOpen={onOpen} onTag={onTag} />)}
        {report.other > 0 && <li className="cx-muted">{t('support.topics.other', { count: report.other })}</li>}
      </ul>
      <div className="d-flex flex-wrap align-items-center gap-3">
        <span className="cx-muted small">{t('support.topics.kept')}</span>
        <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={onDelete}>{t('support.topics.delete')}</button>
      </div>
    </section>
  );
}

function Topic({ topic, canTag, busy, onOpen, onTag }: { topic: SupportTopic; canTag: boolean; busy: boolean; onOpen: (conversationId: string, caseNumber: number | null) => void; onTag: (topic: string) => void }) {
  const { t } = useTranslation();
  const change = topic.before === null ? null : topic.cases - topic.before;
  const trend = change === null ? null
    : topic.cases === 0 ? t('support.topics.gone')
    : topic.before === 0 ? t('support.topics.new')
    : change === 0 ? t('support.topics.same')
    : t(change > 0 ? 'support.topics.more' : 'support.topics.fewer', { count: Math.abs(change) });
  return (
    <li>
      <div className="d-flex flex-wrap align-items-baseline gap-2">
        <strong>{topic.topic}</strong>
        <span>{t('support.topics.summary', { count: topic.cases })}</span>
        {trend && <span className="cx-muted small">{trend}</span>}
      </div>
      {topic.about && <div className="small">{topic.about}</div>}
      {topic.newest.length > 0 && (
        <details className="small mt-1">
          <summary>{t('support.topics.show')}</summary>
          <ul className="list-unstyled ms-3 mb-1">
            {topic.newest.map((item) => (
              <li key={item.conversationId}>
                <button type="button" className="btn btn-link btn-sm p-0 text-start"
                  onClick={() => onOpen(item.conversationId, item.caseNumber)}>
                  {t('support.topics.case', { number: item.caseNumber ?? '' })}{item.subject ? ` · ${item.subject}` : ''}
                </button>
              </li>
            ))}
          </ul>
        </details>
      )}
      {canTag && topic.untagged > 0 && (
        <button type="button" className="btn btn-sm btn-outline-primary mt-1" disabled={busy} title={t('support.topics.tagNamed', { topic: topic.topic })}
          onClick={() => onTag(topic.topic)}>{t('support.topics.tag', { count: topic.untagged })}</button>
      )}
    </li>
  );
}
