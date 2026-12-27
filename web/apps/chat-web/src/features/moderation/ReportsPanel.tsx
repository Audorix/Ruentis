import { useCallback, useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ReportPageResponse, ReportResponse } from '../../shared/api/contracts';
import { Avatar } from '../../shared/components/Avatar';
import { ConfirmDialog, useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { Pagination } from '../../shared/components/Pagination';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import { useRealtime } from '../realtime/RealtimeContext';
import * as api from './moderationApi';

const pageSize = 20;

/**
 * Reports to review (Phase 131): an organization's, or with null the installation's. Shows the copy
 * of the message as it was reported, and what a reviewer can do about it.
 */
export function ReportsPanel({ organizationId }: { organizationId: string | null }) {
  const { t, i18n } = useTranslation();
  const { client } = useRealtime();
  const titleId = useId();
  const [state, setState] = useState<'open' | 'closed'>('open');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<ReportPageResponse | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [closing, setClosing] = useState<ReportResponse | null>(null);
  const [note, setNote] = useState('');
  const [confirm, confirmDialog] = useConfirm();

  const load = useCallback(async () => {
    try {
      const found = await api.listReports(organizationId, state, (page - 1) * pageSize, pageSize);
      // The last report of the last page was handled: one page back.
      if (found.items.length === 0 && page > 1) setPage(page - 1);
      else setData(found);
    } catch (err) {
      setError(err);
    }
  }, [organizationId, state, page]);
  useEffect(() => void load(), [load]);
  useEffect(() => client?.onReportsChanged(() => void load()), [client, load]);

  const show = (next: 'open' | 'closed') => {
    setState(next);
    setPage(1);
    setData(null);
  };

  const act = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
      await load();
    }
  };

  const review = (report: ReportResponse, action: api.ReviewAction) => {
    const name = report.reported?.displayName ?? t('moderation.review.deletedUser');
    const texts = { 'delete-message': ['delete', 'deleteMessage'], 'remove-member': ['remove', 'removeMember'], 'disable-account': ['disable', 'disableAccount'] }[action];
    void confirm({
      title: t(`moderation.confirm.${texts[0]}Title`, { name }),
      text: t(`moderation.confirm.${texts[0]}Text`),
      confirmLabel: t(`moderation.review.${texts[1]}`),
    }).then((ok) => { if (ok) void act(() => api.reviewReport(organizationId, report.id, action)); });
  };

  const pages = Math.max(1, Math.ceil((data?.total ?? 0) / pageSize));
  return (
    <section className="cx-card" aria-labelledby={titleId}>
      {confirmDialog}
      {closing && (
        <ConfirmDialog
          title={t('moderation.confirm.closeTitle')}
          text={t('moderation.confirm.closeText')}
          keepLabel={t('confirm.cancel')}
          confirmLabel={t('moderation.review.close')}
          busyLabel={t('auth.working')}
          closeLabel={t('confirm.close')}
          tone="primary"
          onKeep={() => setClosing(null)}
          onConfirm={() => {
            const report = closing;
            setClosing(null);
            void act(() => api.closeReport(organizationId, report.id, note));
          }}
        >
          <div className="mb-3 text-start">
            <label className="form-label" htmlFor={`${titleId}-note`}>{t('moderation.confirm.closeNote')}</label>
            <textarea id={`${titleId}-note`} className="form-control" rows={3} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
          </div>
        </ConfirmDialog>
      )}
      <h2 id={titleId} className="cx-card-title">{t('moderation.review.title')}</h2>
      <p className="cx-muted">{t(organizationId ? 'moderation.review.organizationIntro' : 'moderation.review.installationIntro')}</p>
      <div className="btn-group mb-3" role="group" aria-label={t('moderation.review.title')}>
        {(['open', 'closed'] as const).map((value) => (
          <button key={value} type="button" className={`btn btn-sm ${state === value ? 'btn-primary' : 'btn-outline-primary'}`} aria-pressed={state === value} onClick={() => show(value)}>
            {t(`moderation.review.${value}`, { count: data?.open ?? 0 })}
          </button>
        ))}
      </div>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {!data && error === null && <p className="cx-muted mb-0">{t('auth.working')}</p>}
      {data?.items.length === 0 && <p className="cx-muted mb-0">{t(state === 'open' ? 'moderation.review.noneOpen' : 'moderation.review.noneClosed')}</p>}
      <ul className="list-unstyled mb-0 d-flex flex-column gap-3">
        {data?.items.map((report) => (
          <Report key={report.id} report={report} showOrganization={!organizationId} language={i18n.language} busy={busy} onReview={(action) => review(report, action)}
            onClose={() => {
              setNote('');
              setClosing(report);
            }} />
        ))}
      </ul>
      {pages > 1 && <Pagination page={page} pages={pages} onPage={setPage} />}
    </section>
  );
}

function Report({ report, showOrganization, language, busy, onReview, onClose }: {
  report: ReportResponse;
  showOrganization: boolean;
  language: string;
  busy: boolean;
  onReview: (action: api.ReviewAction) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const nameOf = (person: { displayName: string } | null) => person?.displayName ?? t('moderation.review.deletedUser');
  const place = report.conversationTitle ? t('moderation.review.inChat', { title: report.conversationTitle }) : report.message ? t('moderation.review.directChat') : t('moderation.review.profile');
  const taken = ([['messageDeleted', report.messageDeleted], ['memberRemoved', report.memberRemoved], ['accountDisabled', report.accountDisabled]] as const).filter(([, did]) => did);
  return (
    <li className="cx-report">
      <div className="d-flex gap-2 align-items-start">
        {report.reported && <Avatar user={report.reported} size="sm" />}
        <div className="min-w-0 flex-grow-1">
          <h3 className="h6 mb-0">{t('moderation.review.reported', { name: nameOf(report.reported) })}</h3>
          <p className="cx-meta mb-1">
            {t('moderation.review.by', { name: nameOf(report.reporter) })} · {place}
            {showOrganization && report.organizationName ? ` · ${report.organizationName}` : ''} · <time dateTime={report.createdAtUtc}>{formatDateTime(report.createdAtUtc, language)}</time>
          </p>
        </div>
        <span className="badge text-bg-warning">{t(`moderation.reasons.${report.reason}`)}</span>
      </div>
      {report.message && (
        <figure className="mb-2">
          <figcaption className="cx-meta">
            {t('moderation.review.message')} · <time dateTime={report.message.sentAtUtc}>{formatDateTime(report.message.sentAtUtc, language)}</time>
          </figcaption>
          {/* Plain text on purpose: links of a reported message are not made clickable. */}
          <blockquote className="cx-quote cx-report-message mb-0">
            {report.message.body || <em>{t('moderation.review.noText')}</em>}
            {report.message.files.length > 0 && <span className="d-block cx-meta">{t('moderation.review.files', { names: report.message.files.join(', ') })}</span>}
          </blockquote>
        </figure>
      )}
      {report.comment && <p className="mb-2"><strong>{t('moderation.review.comment')}:</strong> {report.comment}</p>}
      {taken.length > 0 && (
        <p className="mb-2 d-flex gap-2 flex-wrap">
          {taken.map(([name]) => <span key={name} className="badge text-bg-secondary">{t(`moderation.review.${name}`)}</span>)}
        </p>
      )}
      {report.closedAtUtc ? (
        <p className="cx-meta mb-0">
          {t('moderation.review.closedBy', { name: nameOf(report.closedBy), date: formatDateTime(report.closedAtUtc, language) })}
          {report.closeNote && <span className="d-block">{t('moderation.review.note')}: {report.closeNote}</span>}
        </p>
      ) : (
        <div className="d-flex gap-2 flex-wrap">
          {report.canDeleteMessage && <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => onReview('delete-message')}>{t('moderation.review.deleteMessage')}</button>}
          {report.canRemoveMember && <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => onReview('remove-member')}>{t('moderation.review.removeMember')}</button>}
          {report.canDisableAccount && <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => onReview('disable-account')}>{t('moderation.review.disableAccount')}</button>}
          <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={onClose}>{t('moderation.review.close')}</button>
        </div>
      )}
    </li>
  );
}
