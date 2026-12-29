import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Avatar } from '../../shared/components/Avatar';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import { OrganizationMark } from '../organizations/OrganizationMark';
import * as api from './adminApi';
import { Drawer, EmptyState, Footnote, Loading, PageFooter, PageHead, pageSizes, SearchBox, useLoad } from './ui';

/** Every organization of the installation, and one with its members in a side panel. */
export function OrganizationsPage({ canManage }: { canManage: boolean }) {
  const { t, i18n } = useTranslation();
  const [query, setQuery] = useState('');
  const [submitted, setSubmitted] = useState('');
  const [sort, setSort] = useState('nameAsc');
  const [skip, setSkip] = useState(0);
  const [take, setTake] = useState<number>(pageSizes[0]);
  const [selected, setSelected] = useState<api.AdminOrganization | null>(null);
  const { data, error, reload } = useLoad(() => api.searchOrganizations(submitted, skip, take, sort), [submitted, skip, take, sort]);

  return (
    <section aria-labelledby="admin-organizations-title">
      <PageHead id="admin-organizations-title" title={t('admin.tabs.organizations')} count={data?.total} subtitle={t('admin.organizations.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="cx-adm-panel">
        <form className="cx-adm-toolbar" role="search" onSubmit={(e) => { e.preventDefault(); setSkip(0); setSubmitted(query.trim()); }}>
          <SearchBox id="admin-org-search" label={t('admin.organizations.search')} value={query} onChange={setQuery} />
          <button type="submit" className="btn btn-primary">{t('admin.search')}</button>
          <label className="visually-hidden" htmlFor="admin-org-sort">{t('admin.sortLabel')}</label>
          <select id="admin-org-sort" className="form-select" value={sort} onChange={(e) => { setSkip(0); setSort(e.target.value); }}>
            {['nameAsc', 'nameDesc', 'members'].map((s) => <option key={s} value={s}>{t(`admin.sort.${s}`)}</option>)}
          </select>
        </form>
        {!data ? (
          error === null && <Loading />
        ) : data.items.length === 0 ? (
          submitted || data.total > 0 ? (
            <EmptyState icon="building" title={t('admin.none')} text={t('admin.empty.filters')} action={submitted && (
              <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setQuery(''); setSubmitted(''); setSkip(0); }}>{t('search.clearFilters')}</button>
            )} />
          ) : <EmptyState icon="building" title={t('admin.empty.organizations')} text={t('admin.empty.organizationsText')} />
        ) : (
          <>
            <table className="cx-table cx-adm-table">
              <thead>
                <tr>
                  <th scope="col">{t('admin.organizations.columns.organization')}</th>
                  <th scope="col">{t('admin.organizations.columns.members')}</th>
                  <th scope="col">{t('admin.organizations.columns.created')}</th>
                  <th scope="col" className="cx-table-actions">{t('admin.users.columns.actions')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((o) => (
                  <tr key={o.id}>
                    <td data-label={t('admin.organizations.columns.organization')}>
                      <span className="cx-organization-cell">
                        <OrganizationMark organization={o} />
                        <strong className="text-truncate">{o.name}</strong>
                      </span>
                    </td>
                    <td data-label={t('admin.organizations.columns.members')}>
                      <span className="cx-channel-members"><NavIcon name="people" size={18} />{t('admin.organizations.members', { count: o.members })}</span>
                    </td>
                    <td data-label={t('admin.organizations.columns.created')}>
                      <span className="d-inline-block"><span className="d-block">{new Date(o.createdAtUtc).toLocaleDateString(i18n.language, { day: 'numeric', month: 'short', year: 'numeric' })}</span>
                      <span className="cx-muted small">{new Date(o.createdAtUtc).toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' })}</span></span>
                    </td>
                    <td className="cx-table-actions">
                      <button type="button" className="btn btn-sm btn-outline-secondary cx-icon-button" onClick={() => setSelected(o)}
                        aria-label={t('admin.organizations.viewMembersOf', { name: o.name })}>
                        <NavIcon name="people" size={18} />
                        {t('admin.organizations.viewMembers')}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <PageFooter skip={skip} take={take} total={data.total} noun="organizations" onSkip={setSkip} onTake={(size) => { setSkip(0); setTake(size); }} />
          </>
        )}
      </div>
      <Footnote icon="bank">{t('admin.organizations.footnote')}</Footnote>
      {selected && (
        <Drawer title={selected.name} label={t('admin.organizations.membersOf', { name: selected.name })} onClose={() => setSelected(null)}>
          <OrganizationDetail
            id={selected.id}
            canManage={canManage}
            onChanged={reload}
            onDeleted={() => {
              setSelected(null);
              reload();
            }}
          />
        </Drawer>
      )}
    </section>
  );
}

function OrganizationDetail({ id, canManage, onChanged, onDeleted }: { id: string; canManage: boolean; onChanged: () => void; onDeleted: () => void }) {
  const { t } = useTranslation();
  const { data, setData, error, setError } = useLoad(() => api.getOrganization(id), [id]);
  const [confirm, confirmDialog] = useConfirm();
  const [name, setName] = useState('');
  useEffect(() => {
    if (data) setName(data.organization.name);
  }, [data]);

  const act = async (action: () => Promise<api.AdminOrganizationDetail | void | unknown>) => {
    setError(null);
    try {
      const result = await action();
      if (result && typeof result === 'object' && 'members' in result) setData(result as api.AdminOrganizationDetail);
      else setData(await api.getOrganization(id));
      onChanged();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div>
      {confirmDialog}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {!data ? (
        <Loading />
      ) : (
        <>
          {canManage && (
            <form onSubmit={(e) => { e.preventDefault(); void act(() => api.renameOrganization(id, name)); }}>
              <label className="form-label" htmlFor={`org-name-${id}`}>{t('admin.organizations.name')}</label>
              <div className="d-flex gap-2">
                <input id={`org-name-${id}`} className="form-control" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
                <button type="submit" className="btn btn-outline-primary" disabled={!name.trim() || name.trim() === data.organization.name}>
                  {t('admin.organizations.rename')}
                </button>
              </div>
            </form>
          )}
          <h3 className="cx-section-title mt-3">{t('admin.organizations.members', { count: data.members.length })}</h3>
          <ul className="list-unstyled mb-0 cx-adm-members">
            {data.members.map((m) => (
              <li key={m.userId} className="cx-adm-member">
                <Avatar user={{ id: m.userId, avatar: { initials: m.initials, photoUrl: m.photoUrl ?? null } }} size="sm" />
                <span className="flex-grow-1 min-w-0">
                  <strong className="d-block text-truncate">{m.displayName}</strong>
                  <span className="cx-muted small d-block text-truncate">{m.email}</span>
                </span>
                {canManage ? (
                  <>
                    <label className="visually-hidden" htmlFor={`role-${id}-${m.userId}`}>
                      {t('admin.organizations.role', { name: m.displayName })}
                    </label>
                    <select id={`role-${id}-${m.userId}`} className="form-select form-select-sm w-auto" value={m.role} onChange={(e) => void act(() => api.setMemberRole(id, m.userId, e.target.value))}>
                      {(['owner', 'administrator', 'member'] as const).map((r) => (
                        <option key={r} value={r}>{t(`organizations.roles.${r}`)}</option>
                      ))}
                    </select>
                    <button
                      type="button"
                      className="cx-tool"
                      title={t('admin.organizations.removeNamed', { name: m.displayName })}
                      onClick={() => {
                        void confirm({
                          title: t('confirm.removeMember.title', { name: m.displayName }),
                          text: t('confirm.removeMember.text'),
                          confirmLabel: t('confirm.removeMember.action'),
                        }).then((ok) => { if (ok) void (act(() => api.removeMember(id, m.userId))); });
                      }}
                    >
                      <NavIcon name="trash" size={18} />
                      <span className="visually-hidden">{t('admin.organizations.removeNamed', { name: m.displayName })}</span>
                    </button>
                  </>
                ) : (
                  <span className={`cx-role-pill is-${m.role}`}>{t(`organizations.roles.${m.role}`)}</span>
                )}
              </li>
            ))}
          </ul>
          {canManage && (
            <div className="cx-drawer-actions">
              <button
                type="button"
                className="btn btn-outline-danger"
                onClick={() => {
                  const name = data.organization.name;
                  void confirm({
                    title: t('confirm.deleteOrganization.title', { name }),
                    text: t('confirm.deleteOrganization.text'),
                    confirmLabel: t('organizations.deletion.submit'),
                    typeToConfirm: name,
                    typeLabel: t('organizations.deletion.typeName', { name }),
                  }).then((ok) => {
                    if (!ok) return;
                    setError(null);
                    api.deleteOrganization(id, name).then(onDeleted, setError);
                  });
                }}
              >
                {t('organizations.deletion.submit')}
              </button>
            </div>
          )}
        </>
      )}
    </div>
  );
}
