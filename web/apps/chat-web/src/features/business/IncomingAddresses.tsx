import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { IncomingAddressResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { Field, FormAlert } from '../../shared/components/Field';
import { ShownOnce } from '../../shared/components/ShownOnce';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './businessApi';

/** Phase 169: secret addresses other systems post to. Managers of the channel only. */
export function IncomingAddresses({ channelId, archived }: { channelId: string; archived: boolean }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [addresses, setAddresses] = useState<IncomingAddressResponse[] | null>(null);
  const [name, setName] = useState('');
  const [shown, setShown] = useState<{ name: string; url: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(() => api.listIncomingAddresses(channelId).then(setAddresses), [channelId]);
  useEffect(() => {
    load().catch(setError);
  }, [load]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
    // Also after an error: another manager may have changed the list.
    await load().catch(() => undefined);
  };

  const create = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      const made = await api.createIncomingAddress(channelId, name.trim());
      setShown({ name: made.address.name, url: made.url });
      setName('');
    });
  };
  const replace = async (address: IncomingAddressResponse) => {
    if (!(await confirm({ title: t('incoming.replaceTitle', { name: address.name }), text: t('incoming.replaceText'), confirmLabel: t('incoming.replace') }))) return;
    await run(async () => {
      const made = await api.replaceIncomingAddress(channelId, address.id);
      setShown({ name: address.name, url: made.url });
    });
  };
  const remove = async (address: IncomingAddressResponse) => {
    if (!(await confirm({ title: t('incoming.removeTitle', { name: address.name }), text: t('incoming.removeText'), confirmLabel: t('incoming.remove') }))) return;
    await run(async () => {
      await api.removeIncomingAddress(channelId, address.id);
      setShown(null);
    });
  };

  return (
    <section className="cx-card mt-3" aria-labelledby="incoming-title">
      {dialog}
      <h2 id="incoming-title" className="cx-card-title">{t('incoming.title')}</h2>
      <p className="cx-muted">{t('incoming.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {shown && <ShownOnce key={shown.url} text={t('incoming.once', { name: shown.name })} value={shown.url} onDone={() => setShown(null)} />}
      {addresses && addresses.length > 0 && (
        <ul className="list-unstyled">
          {addresses.map((address) => (
            <li key={address.id} className="cx-deleted-item d-flex flex-wrap align-items-center gap-2">
              <div className="flex-grow-1 text-break">
                <strong>{address.name}</strong>
                <div className="cx-muted small">
                  {t('incoming.ending', { ending: address.ending })} · {address.lastUsedAtUtc ? t('incoming.lastUsed', { date: formatDateTime(address.lastUsedAtUtc, i18n.language) }) : t('incoming.neverUsed')}
                </div>
              </div>
              <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('incoming.replaceNamed', { name: address.name })} onClick={() => void replace(address)}>
                {t('incoming.replace')}
              </button>
              <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('incoming.removeNamed', { name: address.name })} onClick={() => void remove(address)}>
                {t('incoming.remove')}
              </button>
            </li>
          ))}
        </ul>
      )}
      {!archived && (
        <form onSubmit={create}>
          <Field label={t('incoming.name')} hint={t('incoming.nameHint')} placeholder={t('incoming.namePlaceholder')} value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
          <button type="submit" className="btn btn-primary" disabled={busy || !name.trim()}>{t('incoming.add')}</button>
        </form>
      )}
    </section>
  );
}
