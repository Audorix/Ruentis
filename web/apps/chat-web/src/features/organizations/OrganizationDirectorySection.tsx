import { useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import { OrganizationDirectoryGroups } from './OrganizationDirectoryGroups';
import * as api from './organizationsApi';

/** Phase 164: owners connect the organization's directory (Microsoft Entra ID, Okta…), which then manages the members. */
export function OrganizationDirectorySection({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const [confirm, dialog] = useConfirm();
  const [directory, setDirectory] = useState<api.OrganizationDirectory | null>(null);
  const [token, setToken] = useState<string | null>(null);
  const [copied, setCopied] = useState<'address' | 'token' | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    api.getDirectory(organizationId).then(setDirectory, setError);
  }, [organizationId]);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };
  const connect = async () => {
    if (directory?.connected && !(await confirm({ title: t('orgDirectory.newTokenTitle'), text: t('orgDirectory.newTokenText'), confirmLabel: t('orgDirectory.newToken') }))) return;
    await run(async () => {
      const made = await api.createDirectoryToken(organizationId);
      setDirectory(made.directory);
      setToken(made.token);
      setCopied(null);
    });
  };
  const disconnect = async () => {
    if (!(await confirm({ title: t('orgDirectory.disconnectTitle'), text: t('orgDirectory.disconnectText'), confirmLabel: t('orgDirectory.disconnect') }))) return;
    await run(async () => {
      await api.disconnectDirectory(organizationId);
      setToken(null);
      setDirectory(await api.getDirectory(organizationId));
    });
  };
  const value = (name: 'address' | 'token', text: string) => (
    <div className="mb-3">
      <label className="form-label" htmlFor={`${id}-${name}`}>{t(`orgDirectory.${name}`)}</label>
      <div className="input-group">
        <input id={`${id}-${name}`} className="form-control" readOnly value={text} onFocus={(event) => event.currentTarget.select()} />
        <button type="button" className="btn btn-outline-secondary" aria-label={t(`orgDirectory.copy_${name}`)}
          onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(name), () => undefined)}>
          {t(copied === name ? 'orgDirectory.copied' : 'orgDirectory.copy')}
        </button>
      </div>
    </div>
  );

  return (
    <section className="cx-card" aria-labelledby={`${id}-title`}>
      {dialog}
      <h2 id={`${id}-title`} className="cx-card-title">{t('orgDirectory.title')}</h2>
      <p className="cx-muted">{t('orgDirectory.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {directory && !directory.hasVerifiedDomain && <p>{t('orgDirectory.needsDomain')}</p>}
      {directory && !directory.canCreateAccounts && <FormAlert tone="info">{t('orgDirectory.closed')}</FormAlert>}
      {directory?.connected && (
        <>
          <p>
            {t('orgDirectory.people', { count: directory.people })}{' '}
            {directory.lastUsedAtUtc ? t('orgDirectory.lastUsed', { date: formatDateTime(directory.lastUsedAtUtc, i18n.language) }) : t('orgDirectory.neverUsed')}
          </p>
          {value('address', directory.address)}
          {token
            ? <>{value('token', token)}<FormAlert tone="info">{t('orgDirectory.tokenOnce')}</FormAlert></>
            : <p className="cx-muted">{t('orgDirectory.tokenEnding', { ending: directory.tokenEnding })}</p>}
        </>
      )}
      {directory && (
        <div className="d-flex flex-wrap gap-2">
          <button type="button" className={`btn ${directory.connected ? 'btn-outline-primary' : 'btn-primary'}`} disabled={busy || !directory.hasVerifiedDomain} onClick={() => void connect()}>
            {t(directory.connected ? 'orgDirectory.newToken' : 'orgDirectory.connect')}
          </button>
          {directory.connected && <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => void disconnect()}>{t('orgDirectory.disconnect')}</button>}
        </div>
      )}
      {directory?.connected && <OrganizationDirectoryGroups organizationId={organizationId} />}
    </section>
  );
}
