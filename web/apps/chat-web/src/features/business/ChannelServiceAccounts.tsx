import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ChannelServiceAccountResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './businessApi';

/** Phase 177: service accounts an administrator lets post here. Managers of the channel can stop them. */
export function ChannelServiceAccounts({ channelId }: { channelId: string }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [accounts, setAccounts] = useState<ChannelServiceAccountResponse[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(() => api.listChannelServiceAccounts(channelId).then(setAccounts), [channelId]);
  useEffect(() => {
    load().catch(setError);
  }, [load]);

  const stop = async (account: ChannelServiceAccountResponse) => {
    if (!(await confirm({ title: t('incoming.stopTitle', { name: account.name }), text: t('incoming.stopText'), confirmLabel: t('incoming.stop') }))) return;
    setBusy(true);
    setError(null);
    try {
      await api.stopChannelServiceAccount(channelId, account.id);
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
    // Also after an error: an administrator may have changed the list.
    await load().catch(() => undefined);
  };

  if (accounts.length === 0 && error === null) return null;
  return (
    <section className="cx-card mt-3" aria-labelledby="channel-accounts-title">
      {dialog}
      <h2 id="channel-accounts-title" className="cx-card-title">{t('incoming.accountsTitle')}</h2>
      <p className="cx-muted">{t('incoming.accountsHint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <ul className="list-unstyled">
        {accounts.map((account) => (
          <li key={account.id} className="cx-deleted-item d-flex flex-wrap align-items-center gap-2">
            <div className="flex-grow-1 text-break">
              <strong>{account.name}</strong>
              <div className="cx-muted small">
                {account.lastUsedAtUtc ? t('incoming.accountUsed', { date: formatDateTime(account.lastUsedAtUtc, i18n.language) }) : t('incoming.neverUsed')}
              </div>
            </div>
            <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('incoming.stopNamed', { name: account.name })} onClick={() => void stop(account)}>
              {t('incoming.stop')}
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}
