import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { navigate, useLocation } from '../../app/router';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { adminUrl } from './adminRoute';
import { DetailHead, Drawer, EmptyState, ExplorerLink, Loading, PageHead, SearchBox, useLoad } from './ui';

/** Groups of people; the roles given to a group decide what its members may do. `&role=` preselects a role to assign. */
export function GroupsPage({ canManage, canAssignRoles }: { canManage: boolean; canAssignRoles: boolean }) {
  const { t } = useTranslation();
  const { query } = useLocation();
  const groups = useLoad(api.getAccessGroups, []);
  const roles = useLoad(api.getAccessRoles, []);
  const people = useLoad(() => api.searchUsers('', 'enabled', 0, 100), []);
  const [find, setFind] = useState('');
  const [creating, setCreating] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const role = query.get('role');
  const requested = query.get('group');
  const selected = groups.data?.find((group) => group.id === requested) ?? groups.data?.[0];
  const term = find.trim().toLocaleLowerCase();
  const shown = groups.data?.filter((group) => !term || `${group.name} ${group.description}`.toLocaleLowerCase().includes(term)) ?? [];

  const run = async (operation: () => Promise<unknown>): Promise<boolean> => {
    setBusy(true);
    setError(null);
    try {
      await operation();
      return true;
    } catch (e) {
      setError(e);
      return false;
    } finally {
      // Also after a failure: part of it may have happened.
      groups.reload();
      roles.reload();
      setBusy(false);
    }
  };
  const create = canManage && (
    <button type="button" className="btn btn-primary cx-icon-button" onClick={() => { setError(null); setCreating(true); }}>
      <NavIcon name="plus" size={17} />
      {t('admin.groups.create')}
    </button>
  );

  return (
    <section aria-labelledby="admin-groups-title">
      <PageHead id="admin-groups-title" title={t('admin.tabs.groups')} count={groups.data?.length} subtitle={t('admin.groups.subtitle')} actions={create} />
      {error !== null && !creating && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {[groups.error, roles.error, people.error].map((e, index) => e !== null && <FormAlert key={index} tone="danger">{errorMessage(e, t)}</FormAlert>)}
      {!groups.data ? (groups.error === null && <Loading />) : !selected ? (
        <div className="cx-adm-panel"><EmptyState icon="people" title={t('admin.groups.none')} text={t('admin.groups.noneText')} /></div>
      ) : (
        <div className={`cx-adm-split${requested === selected.id ? ' is-detail' : ''}`}>
          <nav className="cx-adm-explorer" aria-label={t('admin.groups.listLabel')}>
            <div className="cx-adm-explorer-top"><SearchBox label={t('admin.groups.find')} value={find} onChange={setFind} /></div>
            {shown.length === 0 && <p className="cx-adm-explorer-none cx-muted" role="status">{t('admin.none')}</p>}
            <div className="cx-adm-group">
              {shown.map((group) => (
                <ExplorerLink key={group.id} to={adminUrl('groups', { group: group.id, role })} icon="people" name={group.name}
                  text={`${t('admin.groups.userCount', { count: group.memberIds.length })} · ${t('admin.groups.roleCount', { count: group.roleIds.length })}`} current={group === selected} />
              ))}
            </div>
          </nav>
          <GroupDetail key={selected.id} group={selected} roles={roles.data ?? []} people={people.data?.items ?? []} busy={busy} canManage={canManage} canAssignRoles={canManage && canAssignRoles}
            initialRole={role ?? ''} run={run} />
        </div>
      )}
      {creating && (
        <CreateGroup people={people.data?.items ?? []} busy={busy} error={error} onClose={() => { setCreating(false); setError(null); }}
          onCreate={async (request, members) => {
            let created: api.AccessControlGroup | null = null;
            const ok = await run(async () => {
              created = await api.createAccessGroup(request);
              for (const userId of members) await api.addAccessGroupMember(created.id, userId);
            });
            // Created, but not everyone was added: the group opens with the error above it.
            const group = created as api.AccessControlGroup | null;
            if (!ok && !group) return;
            setCreating(false);
            if (group) navigate(adminUrl('groups', { group: group.id, role }));
          }} />
      )}
    </section>
  );
}

function GroupDetail({ group, roles, people, busy, canManage, canAssignRoles, initialRole, run }: {
  group: api.AccessControlGroup; roles: api.AccessControlRole[]; people: api.AdminUser[]; busy: boolean; canManage: boolean; canAssignRoles: boolean; initialRole: string;
  run: (operation: () => Promise<unknown>) => Promise<boolean>;
}) {
  const { t } = useTranslation();
  const [user, setUser] = useState('');
  const [role, setRole] = useState(initialRole);
  const personName = (id: string) => {
    const person = people.find((item) => item.id === id);
    return person ? `${person.displayName} · ${person.email}` : id;
  };
  const assignable = roles.filter((item) => !group.roleIds.includes(item.id));
  const chosenRole = assignable.some((item) => item.id === role) ? role : '';
  return (
    <section className="cx-adm-detail" aria-label={t('admin.groups.manageNamed', { name: group.name })}>
      <DetailHead id="group-title" icon="people" title={group.name} text={group.description || undefined} back={{ to: adminUrl('groups'), label: t('admin.groups.all') }} />
      <div className="cx-adm-detail-body">
        <section className="cx-adm-section">
          <h3>{t('admin.groups.members')}</h3>
          {group.memberIds.length === 0 ? <p className="cx-muted">{t('admin.groups.noMembers')}</p> : (
            <ul className="cx-adm-checks">
              {group.memberIds.map((id) => (
                <li key={id}>
                  <span>{personName(id)}</span>
                  {canManage && <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={t('admin.groups.removeNamed', { name: personName(id) })} disabled={busy} onClick={() => void run(() => api.removeAccessGroupMember(group.id, id))}>{t('admin.groups.remove')}</button>}
                </li>
              ))}
            </ul>
          )}
          {canManage && (
            <div className="cx-adm-add">
              <label htmlFor="group-add-user" className="form-label">{t('admin.groups.addUser')}</label>
              <select id="group-add-user" className="form-select" value={user} onChange={(event) => setUser(event.target.value)}>
                <option value="">{t('admin.groups.selectUser')}</option>
                {people.filter((person) => !group.memberIds.includes(person.id)).map((person) => <option key={person.id} value={person.id}>{person.displayName} · {person.email}</option>)}
              </select>
              <button type="button" className="btn btn-outline-primary" disabled={busy || !user} onClick={() => void run(() => api.addAccessGroupMember(group.id, user)).then((ok) => { if (ok) setUser(''); })}>{t('admin.groups.addUser')}</button>
            </div>
          )}
        </section>
        <section className="cx-adm-section">
          <h3>{t('admin.groups.roles')}</h3>
          {group.roleIds.length === 0 ? <p className="cx-muted">{t('admin.groups.noRoles')}</p> : (
            <ul className="cx-adm-checks">
              {group.roleIds.map((id) => {
                const name = roles.find((item) => item.id === id)?.name ?? id;
                return (
                  <li key={id}>
                    <span>{name}</span>
                    {canAssignRoles && <button type="button" className="btn btn-sm btn-outline-secondary" aria-label={t('admin.groups.removeNamed', { name })} disabled={busy} onClick={() => void run(() => api.removeAccessRoleFromGroup(id, group.id))}>{t('admin.groups.removeRole')}</button>}
                  </li>
                );
              })}
            </ul>
          )}
          {canAssignRoles && (
            <div className="cx-adm-add">
              <label htmlFor="group-assign-role" className="form-label">{t('admin.groups.assignRole')}</label>
              <select id="group-assign-role" className="form-select" value={chosenRole} onChange={(event) => setRole(event.target.value)}>
                <option value="">{t('admin.groups.selectRole')}</option>
                {assignable.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
              </select>
              <button type="button" className="btn btn-outline-primary" disabled={busy || !chosenRole} onClick={() => void run(() => api.assignAccessRoleToGroup(chosenRole, group.id))}>{t('admin.groups.assignRole')}</button>
            </div>
          )}
          <p className="cx-adm-note">{t('admin.roles.denyNote')}</p>
        </section>
      </div>
    </section>
  );
}

function CreateGroup({ people, busy, error, onClose, onCreate }: {
  people: api.AdminUser[]; busy: boolean; error: unknown; onClose: () => void; onCreate: (group: { name: string; description: string }, members: string[]) => Promise<void>;
}) {
  const { t } = useTranslation();
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [members, setMembers] = useState<string[]>([]);
  const [find, setFind] = useState('');
  const [confirm, confirmDialog] = useConfirm();
  const term = find.trim().toLocaleLowerCase();
  const shown = people.filter((person) => !term || `${person.displayName} ${person.email}`.toLocaleLowerCase().includes(term));
  const close = () => {
    if (!name && !description && members.length === 0) return onClose();
    void confirm({ title: t('admin.unsaved.title'), text: t('admin.unsaved.text'), confirmLabel: t('admin.unsaved.discard'), keepLabel: t('admin.unsaved.keep') }).then((ok) => { if (ok) onClose(); });
  };
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (name.trim() && !busy) void onCreate({ name, description }, members);
  };
  return (
    <Drawer title={t('admin.groups.create')} label={t('admin.groups.create')} onClose={close}>
      {confirmDialog}
      <form className="cx-adm-drawer-form" onSubmit={submit}>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        <div>
          <label className="form-label" htmlFor="access-group-name">{t('admin.roles.name')}</label>
          <input id="access-group-name" className="form-control" value={name} onChange={(event) => setName(event.target.value)} required maxLength={80} />
        </div>
        <div>
          <label className="form-label" htmlFor="access-group-description">{t('admin.roles.description')}</label>
          <input id="access-group-description" className="form-control" value={description} onChange={(event) => setDescription(event.target.value)} maxLength={300} />
        </div>
        <fieldset>
          <legend className="form-label">{t('admin.groups.addUsers')}</legend>
          <SearchBox label={t('admin.users.search')} value={find} onChange={setFind} />
          <div className="cx-adm-picker">
            {shown.length === 0 && <p className="cx-muted mb-0">{t('admin.none')}</p>}
            {shown.map((person) => (
              <label key={person.id} className="form-check">
                <input className="form-check-input" type="checkbox" checked={members.includes(person.id)}
                  onChange={(event) => setMembers((all) => (event.target.checked ? [...all, person.id] : all.filter((id) => id !== person.id)))} />
                <span className="form-check-label">{person.displayName} · {person.email}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <div className="cx-adm-actions">
          <button className="btn btn-primary" type="submit" disabled={busy || !name.trim()}>{t('admin.groups.create')}</button>
          <button className="btn btn-outline-secondary" type="button" disabled={busy} onClick={close}>{t('confirm.cancel')}</button>
        </div>
      </form>
    </Drawer>
  );
}
