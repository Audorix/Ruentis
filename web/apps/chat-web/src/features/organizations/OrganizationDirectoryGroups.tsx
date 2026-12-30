import { useCallback, useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './organizationsApi';

const focusOnce = (button: HTMLButtonElement | null) => button?.focus();

/** Phase 165: what the directory's groups give. Nothing is saved without seeing first whom it changes. */
export function OrganizationDirectoryGroups({ organizationId }: { organizationId: string }) {
  const { t } = useTranslation();
  const id = useId();
  const [view, setView] = useState<api.DirectoryGroups | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  /** Back to the group's button when its form closes: the page gets shorter, and the focus would be lost. */
  const [closed, setClosed] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const load = useCallback(() => api.getDirectoryGroups(organizationId).then(setView, setError), [organizationId]);
  useEffect(() => void load(), [load]);

  const summary = (gives: api.DirectoryGroupRule) => [
    ...(gives.administrator ? [t('directoryGroups.administrator')] : []),
    ...(view?.accessGroups.filter((g) => g.id === gives.accessGroupId).map((g) => t('directoryGroups.inGroup', { name: g.name })) ?? []),
    ...(view?.workspaces.flatMap((w) => gives.workspaces.filter((r) => r.workspaceId === w.id)
      .map((r) => t(r.administrator ? 'directoryGroups.runsWorkspace' : 'directoryGroups.inWorkspace', { name: w.name }))) ?? []),
  ];

  return (
    <div className="mt-4" role="group" aria-labelledby={`${id}-title`}>
      <h3 id={`${id}-title`} className="h6">{t('directoryGroups.title')}</h3>
      <p className="cx-muted">{t('directoryGroups.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {view?.groups.length === 0 && <p>{t('directoryGroups.none')}</p>}
      <ul className="list-unstyled mb-0">
        {view?.groups.map((group) => {
          const gives = summary(group.gives);
          return (
            <li key={group.id} className="border-top py-3">
              <div className="d-flex flex-wrap align-items-start gap-2">
                <div className="flex-grow-1 text-break" style={{ minWidth: 0, flexBasis: '12rem' }}>
                  <strong>{group.name}</strong> <span className="cx-muted">{t('directoryGroups.people', { count: group.people })}</span>
                  <div className={gives.length === 0 ? 'cx-muted' : undefined}>{gives.length === 0 ? t('directoryGroups.nothing') : gives.join(' · ')}</div>
                </div>
                {open !== group.id && (
                  <button type="button" className="btn btn-sm btn-outline-primary" ref={closed === group.id ? focusOnce : undefined} aria-label={t('directoryGroups.changeNamed', { name: group.name })}
                    onClick={() => { setOpen(group.id); setClosed(null); setSaved(null); }}>{t('directoryGroups.change')}</button>
                )}
              </div>
              {open === group.id && (
                <GroupForm organizationId={organizationId} group={group} view={view} onCancel={() => { setOpen(null); setClosed(group.id); }}
                  onSaved={() => { setOpen(null); setClosed(group.id); setSaved(group.id); void load(); }} />
              )}
              {saved === group.id && <div className="mt-2"><FormAlert tone="success">{t('directoryGroups.saved', { name: group.name })}</FormAlert></div>}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function GroupForm({ organizationId, group, view, onCancel, onSaved }: {
  organizationId: string; group: api.DirectoryGroup; view: api.DirectoryGroups; onCancel: () => void; onSaved: () => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const [gives, setGives] = useState(group.gives);
  const [preview, setPreview] = useState<api.DirectoryGroupPreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const change = (next: api.DirectoryGroupRule) => {
    setGives(next);
    setPreview(null);
  };
  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
      setPreview(null);
    } finally {
      setBusy(false);
    }
  };
  const setWorkspace = (workspaceId: string, role: string) => change({
    ...gives,
    workspaces: [...gives.workspaces.filter((w) => w.workspaceId !== workspaceId), ...(role ? [{ workspaceId, administrator: role === 'administrator' }] : [])],
  });

  return (
    <form className="mt-3" aria-label={t('directoryGroups.changeNamed', { name: group.name })} onSubmit={(event) => {
      event.preventDefault();
      void run(async () => setPreview(await api.previewDirectoryGroup(organizationId, group.id, gives)));
    }}>
      <div className="form-check mb-3">
        <input id={`${id}-admin`} type="checkbox" className="form-check-input" checked={gives.administrator} onChange={(e) => change({ ...gives, administrator: e.target.checked })} />
        <label htmlFor={`${id}-admin`} className="form-check-label">{t('directoryGroups.administrator')}</label>
      </div>
      <div className="mb-3">
        <label htmlFor={`${id}-group`} className="form-label">{t('directoryGroups.accessGroup')}</label>
        <select id={`${id}-group`} className="form-select" value={gives.accessGroupId ?? ''} onChange={(e) => change({ ...gives, accessGroupId: e.target.value || null })}>
          <option value="">{t('directoryGroups.noAccessGroup')}</option>
          {view.accessGroups.map((g) => <option key={g.id} value={g.id}>{g.name}</option>)}
        </select>
      </div>
      {view.workspaces.map((workspace) => {
        const rule = gives.workspaces.find((w) => w.workspaceId === workspace.id);
        return (
          <div className="mb-3" key={workspace.id}>
            <label htmlFor={`${id}-${workspace.id}`} className="form-label">{t('directoryGroups.workspace', { name: workspace.name })}</label>
            <select id={`${id}-${workspace.id}`} className="form-select" value={rule ? (rule.administrator ? 'administrator' : 'member') : ''} onChange={(e) => setWorkspace(workspace.id, e.target.value)}>
              <option value="">{t('directoryGroups.notWorkspace')}</option>
              <option value="member">{t('directoryGroups.member')}</option>
              <option value="administrator">{t('directoryGroups.workspaceAdministrator')}</option>
            </select>
          </div>
        );
      })}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {preview && (
        <div className="mb-3" role="status">
          <p className="mb-2"><strong>{preview.given + preview.taken === 0 ? t('directoryGroups.noChanges')
            : (['given', 'taken'] as const).filter((k) => preview[k] > 0).map((k) => t(`directoryGroups.${k}`, { count: preview[k] })).join(' ')}</strong></p>
          <ul className="mb-2" style={{ maxHeight: '16rem', overflowY: 'auto' }}>
            {preview.changes.map((c, index) => (
              <li key={index}>{t(`directoryGroups.${c.give ? 'gets' : 'loses'}`, { person: c.person, what: t(`directoryGroups.access_${c.access}`, { name: c.name }) })}</li>
            ))}
          </ul>
          {preview.given + preview.taken > preview.changes.length && <p>{t('directoryGroups.more', { count: preview.given + preview.taken - preview.changes.length })}</p>}
          <p className="cx-muted mb-0">{t('directoryGroups.later')}</p>
        </div>
      )}
      <div className="d-flex flex-wrap gap-2">
        {/* A button of its own, not in the place of the other: a double click must not save what nobody has read. */}
        <button type="submit" className={`btn ${preview ? 'btn-outline-primary' : 'btn-primary'}`} disabled={busy}>{t('directoryGroups.preview')}</button>
        {preview && (
          <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void run(async () => {
            await api.saveDirectoryGroup(organizationId, group.id, preview.version, gives);
            onSaved();
          })}>{t('directoryGroups.save')}</button>
        )}
        <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={onCancel}>{t('directoryGroups.cancel')}</button>
      </div>
    </form>
  );
}
