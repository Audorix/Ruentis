import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, navigate, useLocation } from '../../app/router';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon, type NavIconName } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { adminUrl } from './adminRoute';
import { ActionBar, DetailHead, EmptyState, ExplorerLink, Loading, PageHead, SearchBox, Status, TabLinks, useLoad, useUnsavedGuard } from './ui';

type Effect = 'allow' | 'deny';
const newRole = 'new';
const roleIcons: Record<string, NavIconName> = { InstallationAdministrator: 'shield', Auditor: 'eye' };

/** Every installation permission, in the order of the comparison table. */
const permissionOrder = [
  'installation.read', 'installation.manage', 'users.read', 'users.manage', 'organizations.read', 'organizations.manage', 'audit.read', 'installation.demo_data',
] as const;

/** Built-in and custom roles, a comparison of the built-in ones, and the catalog of permissions. */
export function RolesPage({ canManage, canAssignGroups, canReadPermissions }: { canManage: boolean; canAssignGroups: boolean; canReadPermissions: boolean }) {
  const { t } = useTranslation();
  const { query } = useLocation();
  const builtIn = useLoad(api.getRoles, []);
  const custom = useLoad(api.getAccessRoles, []);
  const catalog = useLoad(() => (canReadPermissions ? api.getPermissionCatalog() : Promise.resolve([])), [canReadPermissions]);
  const views = canReadPermissions ? (['roles', 'compare', 'catalog'] as const) : (['roles', 'compare'] as const);
  const view = views.find((name) => name === query.get('view')) ?? 'roles';
  const errors = [builtIn.error, custom.error, catalog.error].filter((e) => e !== null);

  return (
    <section aria-labelledby="admin-roles-title">
      <PageHead id="admin-roles-title" title={t('admin.overview.rolesTitle')} subtitle={t('admin.roles.intro')} actions={canAssignGroups && (
        <Link to={adminUrl('groups')} className="btn btn-outline-secondary cx-icon-button">
          <NavIcon name="people" size={18} />
          {t('admin.roles.manageAssignments')}
        </Link>
      )} />
      <TabLinks label={t('admin.overview.rolesTitle')} items={views.map((name) => ({
        to: adminUrl('roles', { view: name === 'roles' ? null : name }), label: t(`admin.roles.views.${name}`), current: name === view,
      }))} />
      {errors.map((error, index) => <FormAlert key={index} tone="danger">{errorMessage(error, t)}</FormAlert>)}
      {!builtIn.data || !custom.data || !catalog.data ? (errors.length === 0 && <Loading />)
        : view === 'compare' ? <Comparison roles={builtIn.data} />
          : view === 'catalog' ? <Catalog catalog={catalog.data} />
            : (
              <RoleList builtIn={builtIn.data} custom={custom.data} catalog={catalog.data} canManage={canManage} canAssignGroups={canAssignGroups}
                onSaved={(role) => {
                  custom.setData((all) => (all?.some((r) => r.id === role.id) ? all.map((r) => (r.id === role.id ? role : r)) : [...(all ?? []), role]));
                  custom.reload();
                }} />
            )}
      <div className="cx-adm-note is-lock">
        <NavIcon name="lock" size={20} />
        <span><strong>{t('admin.roles.noConversationsTitle')}</strong> {t('admin.roles.noConversationsText')}</span>
      </div>
    </section>
  );
}

function RoleList({ builtIn, custom, catalog, canManage, canAssignGroups, onSaved }: {
  builtIn: api.AdminRole[]; custom: api.AccessControlRole[]; catalog: api.AdminPermissionDefinition[]; canManage: boolean; canAssignGroups: boolean;
  onSaved: (role: api.AccessControlRole) => void;
}) {
  const { t } = useTranslation();
  const { query } = useLocation();
  const [find, setFind] = useState('');
  const requested = query.get('role');
  const creating = requested === newRole && canManage;
  const customRole = creating ? undefined : custom.find((role) => role.id === requested);
  const builtInRole = creating || customRole ? undefined : builtIn.find((role) => role.name === requested) ?? builtIn[0];
  const term = find.trim().toLocaleLowerCase();
  const found = (...texts: string[]) => !term || texts.join(' ').toLocaleLowerCase().includes(term);
  const builtInFound = builtIn.filter((role) => found(t(`admin.roles.names.${role.name}`), t(`admin.roles.descriptions.${role.name}`)));
  const customFound = custom.filter((role) => found(role.name, role.description));
  const back = { to: adminUrl('roles'), label: t('admin.roles.all') };

  return (
    <div className={`cx-adm-split${requested && (creating || customRole || builtInRole?.name === requested) ? ' is-detail' : ''}`}>
      <nav className="cx-adm-explorer" aria-label={t('admin.roles.views.roles')}>
        <div className="cx-adm-explorer-top">
          <p>
            {t('admin.roles.views.roles')} <span className="cx-adm-count">{builtIn.length + custom.length}</span>
            {canManage && <Link to={adminUrl('roles', { role: newRole })} className="btn btn-sm btn-primary ms-auto">{t('admin.roles.create')}</Link>}
          </p>
          <SearchBox label={t('admin.roles.find')} value={find} onChange={setFind} />
        </div>
        {builtInFound.length + customFound.length === 0 && <p className="cx-adm-explorer-none cx-muted" role="status">{t('admin.none')}</p>}
        {builtInFound.length > 0 && (
          <div className="cx-adm-group">
            <p className="cx-adm-group-label">{t('admin.roles.builtIn')}</p>
            {builtInFound.map((role) => (
              <ExplorerLink key={role.name} to={adminUrl('roles', { role: role.name })} icon={roleIcons[role.name] ?? 'shield'} name={t(`admin.roles.names.${role.name}`)}
                text={t('admin.roles.members', { count: role.members })} current={role === builtInRole} />
            ))}
          </div>
        )}
        {(customFound.length > 0 || (!term && custom.length === 0)) && (
          <div className="cx-adm-group">
            <p className="cx-adm-group-label">{t('admin.roles.custom')}</p>
            {custom.length === 0 && <p className="cx-adm-explorer-none cx-muted">{t('admin.roles.noCustom')}</p>}
            {customFound.map((role) => (
              <ExplorerLink key={role.id} to={adminUrl('roles', { role: role.id })} icon="shield" name={role.name}
                text={`${t('admin.roles.permissionCount', { count: role.permissions.length })} · ${t('admin.roles.groupCount', { count: role.groups })}`} current={role === customRole} />
            ))}
          </div>
        )}
      </nav>
      <section className="cx-adm-detail" aria-labelledby="role-title">
        {builtInRole ? (
          <>
            <DetailHead id="role-title" icon={roleIcons[builtInRole.name] ?? 'shield'} title={t(`admin.roles.names.${builtInRole.name}`)} text={t(`admin.roles.descriptions.${builtInRole.name}`)}
              status={<span className="cx-adm-pill">{t('admin.roles.builtInRole')}</span>} back={back} />
            <div className="cx-adm-detail-body">
              <section className="cx-adm-section">
                <h3>{t('admin.roles.capabilities')}</h3>
                <ul className="cx-adm-checks">
                  {permissionOrder.map((permission) => (
                    <li key={permission}><span>{t(`admin.permissions.${permission.replace('.', '_')}`)}</span><Granted granted={builtInRole.permissions.includes(permission)} /></li>
                  ))}
                  <li><span>{t('admin.roles.conversations')}</span><Granted granted={false} /></li>
                </ul>
              </section>
              <p className="cx-adm-note">{t('admin.roles.builtInNote')}</p>
            </div>
          </>
        ) : (creating || customRole) && (
          <RoleEditor key={customRole?.id ?? newRole} role={customRole ?? null} catalog={catalog} canManage={canManage} canAssignGroups={canAssignGroups} back={back} onSaved={onSaved} />
        )}
      </section>
    </div>
  );
}

const effectsOf = (role: api.AccessControlRole | null): Record<string, Effect> => Object.fromEntries((role?.permissions ?? []).map((permission) => [permission.key, permission.effect]));

/** A custom role: each permission is allowed, denied or left alone. */
function RoleEditor({ role, catalog, canManage, canAssignGroups, back, onSaved }: {
  role: api.AccessControlRole | null; catalog: api.AdminPermissionDefinition[]; canManage: boolean; canAssignGroups: boolean; back: { to: string; label: string };
  onSaved: (role: api.AccessControlRole) => void;
}) {
  const { t } = useTranslation();
  const [saved, setSaved] = useState(role);
  const [name, setName] = useState(role?.name ?? '');
  const [description, setDescription] = useState(role?.description ?? '');
  const [effects, setEffects] = useState(() => effectsOf(role));
  const [find, setFind] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState(false);
  const [busy, setBusy] = useState(false);

  const before = effectsOf(saved);
  const changed = name !== (saved?.name ?? '') || description !== (saved?.description ?? '')
    || Object.keys({ ...before, ...effects }).some((key) => before[key] !== effects[key]);
  const guard = useUnsavedGuard(canManage && changed);

  const grantable = catalog.filter((item) => item.scope === 'installation' && item.state === 'implemented');
  // A permission the role already has stays visible, also when the catalog does not offer it.
  const others = Object.keys({ ...before, ...effects }).filter((key) => !grantable.some((item) => item.key === key));
  const rows = [...grantable, ...others.map((key) => ({ key, area: catalog.find((item) => item.key === key)?.area ?? '', description: '' }))]
    .map((item) => ({ ...item, text: t(`admin.permissions.${item.key.replace('.', '_')}`, { defaultValue: item.description }) }));
  const term = find.trim().toLocaleLowerCase();
  const shown = rows.filter((row) => !term || `${row.key} ${row.text}`.toLocaleLowerCase().includes(term));
  const areas = [...new Set(shown.map((row) => row.area))];

  const set = (key: string, effect: string) => {
    setNotice(false);
    setEffects(({ [key]: _, ...rest }) => (effect === '' ? rest : { ...rest, [key]: effect as Effect }));
  };
  const discard = () => {
    setName(saved?.name ?? '');
    setDescription(saved?.description ?? '');
    setEffects(before);
    setError(null);
  };
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (busy || !changed || !name.trim()) return;
    setBusy(true);
    setError(null);
    const request = { name, description, permissions: Object.entries(effects).map(([key, effect]) => ({ key, effect })) };
    (role ? api.updateAccessRole(role.id, request) : api.createAccessRole(request)).then((result) => {
      setSaved(result);
      setName(result.name);
      setDescription(result.description);
      setEffects(effectsOf(result));
      setNotice(true);
      onSaved(result);
      if (!role) navigate(adminUrl('roles', { role: result.id }), { replace: true });
    }).catch(setError).finally(() => setBusy(false));
  };

  return (
    <form className="cx-adm-detail-form" onSubmit={submit}>
      {guard.dialog}
      <DetailHead id="role-title" icon="shield" title={saved?.name ?? t('admin.roles.createTitle')} text={saved?.description || undefined} back={back}
        status={saved && canAssignGroups && <Link className="btn btn-sm btn-outline-secondary" to={adminUrl('groups', { role: saved.id })}>{t('admin.roles.manageAssignments')}</Link>} />
      <div className="cx-adm-detail-body">
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {notice && !changed && <FormAlert tone="success">{t('admin.roles.saved')}</FormAlert>}
        {canManage && (
          <section className="cx-adm-section">
            <div className="cx-adm-fields">
              <div className="cx-adm-field">
                <label className="form-label" htmlFor="access-role-name">{t('admin.roles.name')}</label>
                <input id="access-role-name" className="form-control" value={name} onChange={(event) => { setNotice(false); setName(event.target.value); }} required maxLength={80} />
              </div>
              <div className="cx-adm-field">
                <label className="form-label" htmlFor="access-role-description">{t('admin.roles.description')}</label>
                <input id="access-role-description" className="form-control" value={description} onChange={(event) => { setNotice(false); setDescription(event.target.value); }} maxLength={300} />
              </div>
            </div>
          </section>
        )}
        <section className="cx-adm-section" aria-labelledby="role-permissions-title">
          <div className="cx-adm-section-title">
            <div>
              <h3 id="role-permissions-title">{t('admin.roles.permissions')}</h3>
              <p>{t('admin.roles.denyNote')}</p>
            </div>
            <SearchBox label={t('admin.roles.findPermission')} value={find} onChange={setFind} />
          </div>
          {shown.length === 0 && <p className="cx-muted" role="status">{t(term ? 'admin.none' : 'admin.roles.noPermissions')}</p>}
          {areas.map((area) => (
            <div key={area} className="cx-adm-permissions" role="group" aria-label={area ? t(`admin.permissionCatalog.areas.${area}`) : t('admin.roles.permissions')}>
              {area && <h4>{t(`admin.permissionCatalog.areas.${area}`)}</h4>}
              {shown.filter((row) => row.area === area).map((row) => (
                <div key={row.key} className="cx-adm-permission">
                  <span><strong>{row.text}</strong><code>{row.key}</code></span>
                  <select className={`form-select is-${effects[row.key] ?? 'none'}`} aria-label={t('admin.roles.decisionFor', { key: row.key })} value={effects[row.key] ?? ''} disabled={!canManage}
                    onChange={(event) => set(row.key, event.target.value)}>
                    <option value="">{t('admin.roles.effects.none')}</option>
                    <option value="allow">{t('admin.roles.effects.allow')}</option>
                    <option value="deny">{t('admin.roles.effects.deny')}</option>
                  </select>
                </div>
              ))}
            </div>
          ))}
        </section>
      </div>
      {canManage && (
        <ActionBar changed={changed} message={t(changed ? 'admin.unsaved.state' : 'admin.settings.noChanges')}>
          <button type="button" className="btn btn-outline-secondary" disabled={busy || !changed} onClick={discard}>{t('admin.discard')}</button>
          <button type="submit" className="btn btn-primary" disabled={busy || !changed || !name.trim()}>{t(role ? 'admin.roles.save' : 'admin.roles.create')}</button>
        </ActionBar>
      )}
    </form>
  );
}

function Comparison({ roles }: { roles: api.AdminRole[] }) {
  const { t } = useTranslation();
  return (
    <div className="cx-adm-panel">
      <div className="cx-adm-panel-head"><div><h2>{t('admin.roles.comparison')}</h2><p>{t('admin.roles.subtitle')}</p></div></div>
      <div className="cx-adm-table-wrap">
        <table className="cx-table cx-adm-table">
          <thead>
            <tr>
              <th scope="col">{t('admin.roles.capability')}</th>
              {roles.map((role) => <th key={role.name} scope="col">{t(`admin.roles.names.${role.name}`)}</th>)}
            </tr>
          </thead>
          <tbody>
            {permissionOrder.map((permission) => (
              <tr key={permission}>
                <th scope="row">{t(`admin.permissions.${permission.replace('.', '_')}`)}</th>
                {roles.map((role) => (
                  <td key={role.name} data-label={t(`admin.roles.names.${role.name}`)}>
                    <Granted granted={role.permissions.includes(permission)} />
                    {permission === 'installation.demo_data' && role.permissions.includes(permission) && <span className="cx-adm-pill ms-2">{t('admin.roles.developmentOnly')}</span>}
                  </td>
                ))}
              </tr>
            ))}
            <tr>
              <th scope="row">{t('admin.roles.conversations')}</th>
              {roles.map((role) => <td key={role.name} data-label={t(`admin.roles.names.${role.name}`)}><Granted granted={false} /></td>)}
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  );
}

function Catalog({ catalog }: { catalog: api.AdminPermissionDefinition[] }) {
  const { t } = useTranslation();
  const [find, setFind] = useState('');
  const term = find.trim().toLocaleLowerCase();
  const shown = catalog.filter((item) => !term || [item.key, item.description, t(`admin.permissionCatalog.areas.${item.area}`), t(`admin.permissionCatalog.scopes.${item.scope}`)].join(' ').toLocaleLowerCase().includes(term));
  return (
    <div className="cx-adm-panel">
      <div className="cx-adm-panel-head"><div><h2>{t('admin.permissionCatalog.title')} <span className="cx-adm-count">{shown.length}</span></h2><p>{t('admin.permissionCatalog.intro')}</p></div></div>
      <div className="cx-adm-toolbar"><SearchBox label={t('admin.roles.findPermission')} value={find} onChange={setFind} /></div>
      {shown.length === 0 ? (
        <EmptyState icon="search" title={t('admin.none')} action={<button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setFind('')}>{t('search.clearFilters')}</button>} />
      ) : (
        <div className="cx-adm-table-wrap">
          <table className="cx-table cx-adm-table">
            <thead>
              <tr>
                <th scope="col">{t('admin.permissionCatalog.area')}</th>
                <th scope="col">{t('admin.permissionCatalog.key')}</th>
                <th scope="col">{t('admin.permissionCatalog.scope')}</th>
                <th scope="col">{t('admin.permissionCatalog.state')}</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((item) => (
                <tr key={item.key}>
                  <th scope="row">{t(`admin.permissionCatalog.areas.${item.area}`)}</th>
                  <td data-label={t('admin.permissionCatalog.key')}><code>{item.key}</code></td>
                  <td data-label={t('admin.permissionCatalog.scope')}>{t(`admin.permissionCatalog.scopes.${item.scope}`)}</td>
                  <td data-label={t('admin.permissionCatalog.state')}><Status tone={item.state === 'implemented' ? 'good' : 'neutral'}>{t(`admin.permissionCatalog.states.${item.state}`)}</Status></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function Granted({ granted }: { granted: boolean }) {
  const { t } = useTranslation();
  return <Status tone={granted ? 'good' : 'neutral'}>{granted ? t('admin.roles.allowed') : t('admin.roles.notGranted')}</Status>;
}
