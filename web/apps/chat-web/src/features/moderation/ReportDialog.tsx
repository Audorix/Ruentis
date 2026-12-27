import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { reportReasons, type ReportReason, type UserSummary } from '../../shared/api/contracts';
import { trapTab } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import { blockUser } from '../contacts/contactsApi';
import { sendReport } from './moderationApi';

/** What is reported: a message (with its author), or a person. */
export interface ReportTarget {
  person: UserSummary;
  conversationId?: string | undefined;
  messageId?: string | undefined;
  /** The organization of the chat, whose owners and administrators review it; absent for personal chats. */
  organizationName?: string | null | undefined;
  /** Offers to block the person as well (not when they are blocked already, nor for website visitors). */
  canBlock: boolean;
}

/** Reports a message or a person (Phase 131) and says who will see what before it is sent. */
export function ReportDialog({ target, onClose }: { target: ReportTarget; onClose: () => void }) {
  const { t } = useTranslation();
  const id = useId();
  const [reason, setReason] = useState<ReportReason | null>(null);
  const [comment, setComment] = useState('');
  const [block, setBlock] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [result, setResult] = useState<'sent' | 'sentBlocked' | 'blockFailed' | null>(null);
  const first = useRef<HTMLInputElement>(null);
  const done = useRef<HTMLButtonElement>(null);
  const name = target.person.displayName;

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    first.current?.focus();
    return () => opener?.focus?.();
  }, []);
  useEffect(() => {
    if (result) done.current?.focus();
  }, [result]);

  const send = async () => {
    if (!reason || busy) return;
    setBusy(true);
    setError(null);
    try {
      await sendReport({ conversationId: target.conversationId ?? null, messageId: target.messageId ?? null, userId: target.person.id, reason, comment: comment.trim() || null });
      if (target.canBlock && block) await blockUser(target.person.id).then(() => setResult('sentBlocked'), () => setResult('blockFailed'));
      else setResult('sent');
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cx-dialog-backdrop" onMouseDown={(e) => { if (e.target === e.currentTarget && !busy) onClose(); }}>
      <div className="cx-dialog cx-report-dialog" role="dialog" aria-modal="true" aria-labelledby={`${id}-title`}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            e.stopPropagation();
            if (!busy) onClose();
          } else {
            trapTab(e);
          }
        }}>
        <h2 id={`${id}-title`} className="cx-card-title">
          {target.messageId ? t('moderation.dialog.messageTitle') : t('moderation.dialog.personTitle', { name })}
        </h2>
        {result ? (
          <>
            <FormAlert tone={result === 'blockFailed' ? 'info' : 'success'}>{t(`moderation.dialog.${result}`, { name })}</FormAlert>
            <button ref={done} type="button" className="btn btn-primary" onClick={onClose}>{t('moderation.dialog.done')}</button>
          </>
        ) : (
          <form onSubmit={(e) => { e.preventDefault(); void send(); }}>
            <p className="cx-muted">
              {target.organizationName ? t('moderation.dialog.toOrganization', { organization: target.organizationName }) : t('moderation.dialog.toInstallation')}{' '}
              {t(target.messageId ? 'moderation.dialog.seeMessage' : 'moderation.dialog.seePerson')} {t('moderation.dialog.notTold', { name })}
            </p>
            {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
            <fieldset className="mb-3">
              <legend className="form-label fs-6">{t('moderation.dialog.reason')}</legend>
              {reportReasons.map((value, index) => (
                <div className="form-check" key={value}>
                  <input ref={index === 0 ? first : undefined} className="form-check-input" type="radio" name={`${id}-reason`} id={`${id}-${value}`}
                    checked={reason === value} onChange={() => setReason(value)} />
                  <label className="form-check-label" htmlFor={`${id}-${value}`}>{t(`moderation.reasons.${value}`)}</label>
                </div>
              ))}
            </fieldset>
            <div className="mb-3">
              <label className="form-label" htmlFor={`${id}-comment`}>{t('moderation.dialog.comment')}</label>
              <textarea id={`${id}-comment`} className="form-control" rows={3} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />
            </div>
            {target.canBlock && (
              <div className="form-check mb-3">
                <input className="form-check-input" type="checkbox" id={`${id}-block`} checked={block} onChange={(e) => setBlock(e.target.checked)} />
                <label className="form-check-label" htmlFor={`${id}-block`}>{t('moderation.dialog.block', { name })}</label>
              </div>
            )}
            <div className="cx-confirm-actions">
              <button type="button" className="btn btn-outline-primary" onClick={onClose} disabled={busy}>{t('moderation.dialog.cancel')}</button>
              <button type="submit" className="btn btn-danger" disabled={busy || !reason}>{busy ? t('auth.working') : t('moderation.dialog.send')}</button>
            </div>
          </form>
        )}
      </div>
    </div>
  );
}
