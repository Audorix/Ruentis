import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';

const platformName = { android: 'Android', ios: 'iOS' } as const;

/** Phase 146: crashes of the mobile app that people agreed to report. Not shown while there are none. */
export function AppCrashesPanel({ canManage }: { canManage: boolean }) {
  const { t, i18n } = useTranslation();
  const [crashes, setCrashes] = useState<api.AppCrash[]>([]);
  const [error, setError] = useState<unknown>(null);
  const [confirm, dialog] = useConfirm();
  useEffect(() => {
    let current = true;
    api.getAppCrashes().then((value) => current && setCrashes(value), () => undefined);
    return () => {
      current = false;
    };
  }, []);
  if (crashes.length === 0) return null;

  const when = (at: string) => formatDateTime(at, i18n.language);
  const remove = async (id: string | null) => {
    setError(null);
    try {
      await api.deleteAppCrashes(id);
      setCrashes((all) => (id ? all.filter((c) => c.id !== id) : []));
    } catch (err) {
      setError(err);
    }
  };
  const removeAll = async () => {
    if (await confirm({ title: t('admin.crashes.deleteAllTitle'), text: t('admin.crashes.deleteAllText'), confirmLabel: t('admin.crashes.deleteAll') })) await remove(null);
  };
  const download = () => {
    const url = URL.createObjectURL(new Blob([JSON.stringify(crashes, null, 2)], { type: 'application/json' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'app-crashes.json';
    link.click();
    URL.revokeObjectURL(url);
  };

  return (
    <section className="cx-card cx-admin-panel mt-3" aria-labelledby="admin-crashes-title">
      <h3 id="admin-crashes-title">{t('admin.crashes.title')}</h3>
      <p className="cx-muted">{t('admin.crashes.subtitle')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <ul className="list-unstyled cx-admin-crashes">
        {crashes.map((c) => (
          <li key={c.id}>
            <details>
              <summary>
                <strong>{[c.name, c.message].filter(Boolean).join(': ') || t('admin.crashes.unnamed')}</strong>
                <span className="cx-muted d-block">
                  {t('admin.crashes.times', { count: c.count })} · {platformName[c.platform]} · {t('admin.crashes.app', { version: c.appVersion })} · {when(c.lastSeenAtUtc)}
                </span>
              </summary>
              <dl className="cx-admin-details cx-admin-recovery">
                <dt>{t('admin.crashes.firstSeen')}</dt>
                <dd>{when(c.firstSeenAtUtc)}</dd>
                <dt>{t('admin.crashes.device')}</dt>
                <dd>{[c.device, `${platformName[c.platform]} ${c.osVersion}`].filter(Boolean).join(', ')}</dd>
                <dt>{t('admin.crashes.build')}</dt>
                <dd>{c.build || '–'}</dd>
                <dt>{t('admin.crashes.screen')}</dt>
                <dd><code>{c.screen || '–'}</code></dd>
              </dl>
              {c.stack && <pre tabIndex={0} aria-label={t('admin.crashes.stack')}>{c.stack}</pre>}
              {canManage && <button type="button" className="btn btn-outline-danger btn-sm" onClick={() => void remove(c.id)}>{t('admin.crashes.delete')}</button>}
            </details>
          </li>
        ))}
      </ul>
      <div className="d-flex flex-wrap gap-2">
        <button type="button" className="btn btn-outline-secondary" onClick={download}>{t('admin.crashes.download')}</button>
        {canManage && <button type="button" className="btn btn-outline-danger" onClick={() => void removeAll()}>{t('admin.crashes.deleteAll')}</button>}
      </div>
      {dialog}
    </section>
  );
}
