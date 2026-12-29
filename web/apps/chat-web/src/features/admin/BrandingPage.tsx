import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { CopyrightNotice } from '../../shared/CopyrightNotice';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { useAuth } from '../auth/AuthContext';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { Loading, PageHead, Panel, Status, useLoad } from './ui';

/**
 * The copyright notice the license requires on every page, and the branding removal key from Audorix that
 * hides it. The key is checked offline; one that is not valid here is refused, and the notice stays.
 */
export function BrandingPage({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation();
  const { refresh } = useAuth();
  const { data, setData, error, setError } = useLoad(api.getBranding, []);
  const [key, setKey] = useState('');
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirm, confirmDialog] = useConfirm();

  const run = async (action: () => Promise<api.AdminBranding>, done: string) => {
    setError(null);
    setNotice(null);
    setBusy(true);
    try {
      setData(await action());
      setKey('');
      setNotice(done);
      // The notice on this page follows at once.
      void refresh();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };
  const save = (event: FormEvent) => {
    event.preventDefault();
    void run(() => api.saveBranding(key), t('admin.branding.saved'));
  };
  const remove = () => void confirm({
    title: t('admin.branding.removeConfirm.title'),
    text: t('admin.branding.removeConfirm.text'),
    confirmLabel: t('admin.branding.removeConfirm.action'),
  }).then((ok) => { if (ok) void run(api.removeBranding, t('admin.branding.removed')); });

  return (
    <section aria-labelledby="admin-branding-title">
      <PageHead id="admin-branding-title" title={t('admin.branding.title')} subtitle={t('admin.branding.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {notice && <FormAlert tone="success">{notice}</FormAlert>}
      {!data ? (error === null && <Loading />) : (
        <div className="cx-adm-columns">
          <Panel title={t('admin.branding.keyId')} action={(
            <Status tone={data.brandingRemoved ? 'good' : data.status === 'none' ? 'neutral' : 'warn'}>{t(`admin.branding.status.${data.status}`)}</Status>
          )}>
            <div className="cx-adm-panel-body">
              {data.status !== 'none' && data.status !== 'active' && (
                <FormAlert tone="info">{t(`admin.branding.statusHelp.${data.status}`, { date: data.expiresOn, domains: data.domains.join(', '), host: data.host })}</FormAlert>
              )}
              {data.keyId && (
                <dl className="cx-adm-facts is-plain">
                  <dt>{t('admin.branding.licensee')}</dt>
                  <dd>{data.licensee}</dd>
                  <dt>{t('admin.branding.domains')}</dt>
                  <dd>{data.domains.join(', ')}</dd>
                  <dt>{t('admin.branding.host')}</dt>
                  <dd>{data.host ?? '—'}</dd>
                  <dt>{t('admin.branding.issuedOn')}</dt>
                  <dd>{data.issuedOn}</dd>
                  <dt>{t('admin.branding.expiresOn')}</dt>
                  <dd>{data.expiresOn ?? t('admin.branding.never')}</dd>
                  <dt>{t('admin.branding.keyId')}</dt>
                  <dd><code>{data.keyId}</code></dd>
                </dl>
              )}
              {data.locked ? (
                <p className="cx-adm-source is-locked"><NavIcon name="lock" size={13} />{t('admin.branding.locked', { source: data.source })}</p>
              ) : canManage && (
                <form onSubmit={save}>
                  <label htmlFor="branding-key" className="form-label">{t('admin.branding.keyLabel')}</label>
                  <textarea id="branding-key" className="form-control font-monospace" rows={4} value={key} spellCheck={false} autoComplete="off"
                    aria-describedby="branding-key-help" onChange={(event) => setKey(event.target.value)} />
                  <p id="branding-key-help" className="form-text">{t('admin.branding.keyHelp')}</p>
                  <div className="cx-adm-actions">
                    <button type="submit" className="btn btn-primary" disabled={busy || !key.trim()}>{t('admin.branding.save')}</button>
                    {data.source === 'database' && (
                      <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={remove}>{t('admin.branding.remove')}</button>
                    )}
                  </div>
                </form>
              )}
              <p className="cx-adm-note">{t('admin.branding.howTo')}</p>
            </div>
          </Panel>
          <Panel title={t('admin.branding.previewTitle')}>
            <div className="cx-adm-panel-body">
              <p>{data.brandingRemoved ? t('admin.branding.noticeHidden') : t('admin.branding.noticeShown')}</p>
              <div className="cx-adm-preview">
                <strong>{t('nav.brandName')}</strong>
                {data.brandingRemoved ? <span className="cx-muted">{t('admin.branding.previewHidden')}</span> : <CopyrightNotice className="cx-adm-preview-notice" />}
              </div>
            </div>
          </Panel>
        </div>
      )}
      {confirmDialog}
    </section>
  );
}
