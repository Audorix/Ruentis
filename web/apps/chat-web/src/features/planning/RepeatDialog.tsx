import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FormAlert } from '../../shared/components/Field';
import { toPlainText } from '../../shared/richText';
import { errorMessage } from '../auth/errors';
import { createRecurring } from './recurringApi';
import { RepeatFields, defaultSchedule, describeSchedule, isComplete } from './RepeatFields';

/** Phase 174: sends the text from the message box again and again. */
export function RepeatDialog({ conversationId, body, mentionUserIds, onClose, onCreated }: {
  conversationId: string; body: string; mentionUserIds: string[]; onClose: () => void; onCreated: (notice: string) => void;
}) {
  const { t } = useTranslation();
  const [schedule, setSchedule] = useState(() => defaultSchedule());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const dialog = useRef<HTMLDivElement>(null);
  useEffect(() => dialog.current?.focus(), []);

  const create = async () => {
    setBusy(true);
    setError(null);
    try {
      await createRecurring(conversationId, { body, schedule, mentionUserIds });
      onCreated(t('planning.repeating.created', { when: describeSchedule(schedule, t) }));
    } catch (err) {
      setError(err);
      setBusy(false);
    }
  };

  return (
    <div className="cx-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div ref={dialog} className="cx-modal" role="dialog" aria-modal="true" aria-labelledby="repeat-title" tabIndex={-1} onKeyDown={(e) => e.key === 'Escape' && onClose()}>
        <div className="d-flex justify-content-between align-items-start gap-2 mb-2">
          <h3 id="repeat-title" className="h5 mb-0">{t('planning.repeating.title')}</h3>
          <button type="button" className="btn-close" aria-label={t('conversations.cancel')} onClick={onClose} />
        </div>
        <p className="cx-mention-text">{toPlainText(body)}</p>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        <form onSubmit={(e) => { e.preventDefault(); void create(); }}>
          <RepeatFields id="repeat" value={schedule} onChange={setSchedule} />
          <p className="cx-meta">{t('planning.repeating.hint')}</p>
          <div className="d-flex gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !isComplete(schedule)}>{t('planning.repeating.start')}</button>
            <button type="button" className="btn btn-outline-secondary" onClick={onClose}>{t('conversations.cancel')}</button>
          </div>
        </form>
      </div>
    </div>
  );
}
