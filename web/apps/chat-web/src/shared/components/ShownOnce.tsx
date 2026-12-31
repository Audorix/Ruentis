import { useState } from 'react';
import { useTranslation } from 'react-i18next';

/** A key, secret or secret address, visible until the person says it is saved. */
export function ShownOnce({ text, value, onDone }: { text: string; value: string; onDone: () => void }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <div className="alert alert-info" role="status">
      <p className="mb-2">{text}</p>
      <code className="d-block text-break mb-2">{value}</code>
      <div className="d-flex flex-wrap align-items-center gap-2">
        <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => void navigator.clipboard.writeText(value).then(() => setCopied(true), () => undefined)}>
          {t('integrations.copy')}
        </button>
        <button type="button" className="btn btn-sm btn-primary" onClick={onDone}>{t('integrations.done')}</button>
        {copied && <span>{t('integrations.copied')}</span>}
      </div>
    </div>
  );
}
