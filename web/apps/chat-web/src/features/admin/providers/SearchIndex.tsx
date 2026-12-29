import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useConfirm } from '../../../shared/components/ConfirmDialog';
import { FormAlert } from '../../../shared/components/Field';
import { errorMessage } from '../../auth/errors';
import * as api from '../adminApi';
import { IconTile, Loading, useLoad } from '../ui';

/** The search index (Phase 14): provider in use, changes waiting, and a rebuild. */
export function SearchIndex({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation();
  const { data, setData, error, setError } = useLoad(api.getSearchStatus, []);
  const [notice, setNotice] = useState<string | null>(null);
  const [confirm, confirmDialog] = useConfirm();
  const rebuild = async () => {
    const ok = await confirm({
      title: t('confirm.rebuildIndex.title'),
      text: t('confirm.rebuildIndex.text'),
      confirmLabel: t('confirm.rebuildIndex.action'),
      tone: 'primary',
    });
    if (!ok) return;
    setError(null);
    setNotice(null);
    try {
      const { queued } = await api.rebuildSearchIndex();
      setNotice(t('admin.searchIndex.rebuilt', { count: queued }));
      setData(await api.getSearchStatus());
    } catch (err) {
      setError(err);
    }
  };
  return (
    <div className="cx-adm-detail-body">
      {confirmDialog}
      <section className="cx-adm-section" aria-labelledby="search-index-title">
        <h3 id="search-index-title">{t('admin.searchIndex.title')}</h3>
        <p className="cx-muted">{t('admin.searchIndex.hint')}</p>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {notice && <FormAlert tone="success">{notice}</FormAlert>}
        {!data ? (error === null && <Loading />) : (
          <div className="cx-adm-tile">
            <IconTile icon="search" tone="neutral" />
            <div>
              <strong>{data.enabled ? data.provider : t('admin.off')}</strong>
              <p>{t('admin.searchIndex.status', { provider: data.provider, count: data.pending })}</p>
            </div>
            {canManage && <button type="button" className="btn btn-outline-primary" onClick={() => void rebuild()}>{t('admin.searchIndex.rebuild')}</button>}
          </div>
        )}
      </section>
    </div>
  );
}
