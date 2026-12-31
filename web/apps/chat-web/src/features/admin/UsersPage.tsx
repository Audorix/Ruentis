import { useState, type FormEvent } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Avatar } from '../../shared/components/Avatar';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { RowMenu, type RowMenuItem } from '../../shared/components/RowMenu';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { Drawer, EmptyState, Footnote, Loading, PageFooter, PageHead, pageSizes, SearchBox, Status, useLoad } from './ui';

/** Accounts: search, filters, a page of a table, and one account in a side panel. */
export function UsersPage({ canManage, canReadPermissions, currentUserId }: { canManage: boolean; canReadPermissions: boolean; currentUserId: string }) {
  const { t, i18n } = useTranslation();
  const [query, setQuery] = useState('');
  const [submitted, setSubmitted] = useState('');
  const [status, setStatus] = useState('all');
  const [sort, setSort] = useState('nameAsc');
  const [skip, setSkip] = useState(0);
  const [take, setTake] = useState<number>(pageSizes[0]);
  const [notice, setNotice] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const { data, setData, error, setError } = useLoad(() => api.searchUsers(submitted, status, skip, take, 'all', sort), [submitted, status, skip, take, sort]);
  const [confirm, confirmDialog] = useConfirm();

  const replace = (updated: api.AdminUser) => setData((page) => page && { ...page, items: page.items.map((u) => (u.id === updated.id ? updated : u)) });
  const act = async (action: () => Promise<api.AdminUser | unknown>, success?: string) => {
    setError(null);
    setNotice(null);
    try {
      const result = await action();
      if (result && typeof result === 'object' && 'email' in result) replace(result as api.AdminUser);
      if (success) setNotice(success);
    } catch (err) {
      setError(err);
    }
  };

  const actions: UserActions = {
    enable: (u) => void act(() => api.enableUser(u.id)),
    disable: (u) => void confirm({
      title: t('confirm.disableUser.title', { name: u.displayName }),
      text: t('confirm.disableUser.text'),
      confirmLabel: t('confirm.disableUser.action'),
    }).then((ok) => { if (ok) void (act(() => api.disableUser(u.id))); }),
    signOut: (u) => void act(async () => {
      await api.revokeUserSessions(u.id);
      return { ...u, activeSessions: 0 };
    }, t('admin.users.signedOut', { name: u.displayName })),
    resetTwoStep: (u) => void confirm({
      title: t('admin.users.twoStep.resetTitle', { name: u.displayName }),
      text: t('admin.users.twoStep.resetText'),
      confirmLabel: t('admin.users.twoStep.reset'),
    }).then((ok) => { if (ok) void act(() => api.resetUserTwoStep(u.id), t('admin.users.twoStep.resetDone', { name: u.displayName })); }),
    confirm: (u) => void act(() => api.confirmUserEmail(u.id)),
    resend: (u) => void act(() => api.resendConfirmation(u.id), t('admin.users.resent')),
    remove: (u) => void confirm({
      title: t('confirm.deleteUser.title', { name: u.displayName }),
      text: t('confirm.deleteUser.text'),
      confirmLabel: t('confirm.deleteUser.action'),
    }).then((ok) => { if (ok) void (act(async () => {
      await api.deleteUser(u.id);
      setSelected(null);
      setData((page) => page && { ...page, total: page.total - 1, items: page.items.filter((x) => x.id !== u.id) });
    }, t('admin.users.deleted', { name: u.displayName }))); }),
  };

  const search = (event: FormEvent) => {
    event.preventDefault();
    setSkip(0);
    setSubmitted(query.trim());
  };
  const filterBy = (set: (value: string) => void) => (value: string) => {
    setSkip(0);
    set(value);
  };
  const shown = data?.items.find((u) => u.id === selected) ?? null;

  return (
    <section aria-labelledby="admin-users-title">
      {confirmDialog}
      <PageHead id="admin-users-title" title={t('admin.tabs.users')} count={data?.total} subtitle={t('admin.users.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {notice && <FormAlert tone="success">{notice}</FormAlert>}
      <div className="cx-adm-panel">
        <form className="cx-adm-toolbar" onSubmit={search} role="search">
          <SearchBox id="admin-user-search" label={t('admin.users.search')} value={query} onChange={setQuery} />
          <label className="visually-hidden" htmlFor="admin-user-status">{t('admin.users.statusLabel')}</label>
          <select id="admin-user-status" className="form-select" value={status} onChange={(e) => filterBy(setStatus)(e.target.value)}>
            {['all', 'enabled', 'disabled', 'unconfirmed', 'twoStepOn', 'twoStepOff', 'noPassword'].map((f) => <option key={f} value={f}>{t(`admin.users.status.${f}`)}</option>)}
          </select>
          <button type="submit" className="btn btn-primary">{t('admin.search')}</button>
          <label className="visually-hidden" htmlFor="admin-user-sort">{t('admin.sortLabel')}</label>
          <select id="admin-user-sort" className="form-select" value={sort} onChange={(e) => filterBy(setSort)(e.target.value)}>
            {['nameAsc', 'nameDesc'].map((s) => <option key={s} value={s}>{t(`admin.sort.${s}`)}</option>)}
          </select>
        </form>
        {status === 'noPassword' && <p className="cx-adm-note cx-muted">{t('admin.users.noPasswordHint')}</p>}
        {!data ? (
          error === null && <Loading />
        ) : data.items.length === 0 ? (
          <EmptyState icon="user" title={t('admin.none')} text={t('admin.empty.filters')} action={(submitted || status !== 'all') && (
            <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setQuery(''); setSubmitted(''); setStatus('all'); setSkip(0); }}>{t('search.clearFilters')}</button>
          )} />
        ) : (
          <>
            <table className="cx-table cx-adm-table cx-adm-users">
              <thead>
                <tr>
                  <th scope="col">{t('admin.users.columns.user')}</th>
                  <th scope="col">{t('admin.users.columns.status')}</th>
                  <th scope="col">{t('admin.users.lastSignIn')}</th>
                  <th scope="col">{t('admin.users.columns.sessions')}</th>
                  <th scope="col">{t('admin.users.columns.organizations')}</th>
                  <th scope="col" className="cx-table-actions">{t('admin.users.columns.actions')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((u) => (
                  <tr key={u.id} className={u.disabled ? 'is-disabled' : undefined}>
                    <td data-label={t('admin.users.columns.user')}>
                      <span className="cx-adm-person">
                        <Avatar user={{ id: u.id, avatar: { initials: u.initials, photoUrl: u.photoUrl ?? null } }} size="sm" />
                        <span className="min-w-0">
                          <strong className="d-block text-truncate">{u.displayName}</strong>
                          <span className="cx-muted small d-block text-truncate">{u.email}</span>
                        </span>
                      </span>
                    </td>
                    <td data-label={t('admin.users.columns.status')}><UserStatus user={u} /></td>
                    <td data-label={t('admin.users.lastSignIn')} className="cx-muted">
                      {u.lastSignInAtUtc ? formatDateTime(u.lastSignInAtUtc, i18n.language) : t('admin.never')}
                    </td>
                    <td data-label={t('admin.users.columns.sessions')}>
                      <span title={t('admin.users.sessions', { count: u.activeSessions })}>{u.activeSessions}</span>
                    </td>
                    <td data-label={t('admin.users.columns.organizations')}>{u.organizations}</td>
                    <td className="cx-table-actions">
                      <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setSelected(u.id)} aria-label={t('admin.users.manageNamed', { name: u.displayName })}>
                        {t('admin.manage')}
                      </button>
                      <RowMenu label={t('admin.users.moreFor', { name: u.displayName })} items={userMenu(u, canManage, currentUserId, t, actions, () => setSelected(u.id))} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <PageFooter skip={skip} take={take} total={data.total} noun="users" onSkip={setSkip} onTake={(size) => { setSkip(0); setTake(size); }} />
          </>
        )}
      </div>
      <Footnote>{t('admin.users.footnote')}</Footnote>
      {shown && <UserPanel user={shown} canManage={canManage} canReadPermissions={canReadPermissions} self={shown.id === currentUserId} actions={actions} onClose={() => setSelected(null)} />}
    </section>
  );
}

interface UserActions {
  enable: (u: api.AdminUser) => void;
  disable: (u: api.AdminUser) => void;
  signOut: (u: api.AdminUser) => void;
  resetTwoStep: (u: api.AdminUser) => void;
  confirm: (u: api.AdminUser) => void;
  resend: (u: api.AdminUser) => void;
  remove: (u: api.AdminUser) => void;
}

function userMenu(u: api.AdminUser, canManage: boolean, currentUserId: string, t: TFunction, on: UserActions, open: () => void): RowMenuItem[] {
  const items: RowMenuItem[] = [{ icon: 'eye', label: t('admin.users.viewDetails'), onSelect: open }];
  if (!canManage) return items;
  if (u.activeSessions > 0) items.push({ icon: 'leave', label: t('admin.users.signOut'), onSelect: () => on.signOut(u) });
  if ((u.twoStep === 'on' || u.twoStep === 'passkey') && u.id !== currentUserId) items.push({ icon: 'shield', label: t('admin.users.twoStep.reset'), onSelect: () => on.resetTwoStep(u) });
  if (!u.emailConfirmed) items.push({ icon: 'check', label: t('admin.users.confirm'), onSelect: () => on.confirm(u) });
  if (u.disabled) items.push({ icon: 'check', label: t('admin.users.enableAccount'), onSelect: () => on.enable(u), separated: true });
  else if (u.id !== currentUserId) items.push({ icon: 'block', label: t('admin.users.disableAccount'), onSelect: () => on.disable(u), separated: true });
  if (u.id !== currentUserId) items.push({ icon: 'trash', label: t('admin.users.deleteAccount'), onSelect: () => on.remove(u), danger: true });
  return items;
}

function UserStatus({ user }: { user: api.AdminUser }) {
  const { t } = useTranslation();
  return (
    <span className="cx-adm-inline">
      <Status tone={user.disabled ? 'bad' : user.lockedOut ? 'warn' : 'good'}>
        {user.disabled ? t('admin.users.disabled') : user.lockedOut ? t('admin.users.lockedOut') : t('admin.users.enabled')}
      </Status>
      {!user.emailConfirmed && <span className="cx-adm-pill" title={t('admin.users.unconfirmed')}>{t('admin.users.unconfirmedShort')}</span>}
    </span>
  );
}

/** A user's details and account actions in a side panel. */
function UserPanel({ user, canManage, canReadPermissions, self, actions, onClose }: { user: api.AdminUser; canManage: boolean; canReadPermissions: boolean; self: boolean; actions: UserActions; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const [review, setReview] = useState<api.EffectiveAccessReview | null>(null);
  const [reviewContexts, setReviewContexts] = useState<api.EffectiveAccessReviewContext[]>([]);
  const [reviewContext, setReviewContext] = useState<api.EffectiveAccessReviewContext | null>(null);
  const [reviewOpen, setReviewOpen] = useState(false);
  const [reviewLoading, setReviewLoading] = useState(false);
  const [reviewError, setReviewError] = useState(false);
  const loadReview = async (context?: api.EffectiveAccessReviewContext) => {
    if (reviewOpen && !context) { setReviewOpen(false); return; }
    setReviewOpen(true);
    setReviewLoading(true);
    setReviewError(false);
    try {
      const contexts = reviewContexts.length ? reviewContexts : await api.getEffectiveAccessReviewContexts(user.id);
      setReviewContexts(contexts);
      const selected = context ?? reviewContext ?? contexts[0];
      if (!selected) throw new Error('No review context is available.');
      setReviewContext(selected);
      setReview(await api.getEffectiveAccessReview(user.id, selected));
    }
    catch { setReviewError(true); }
    finally { setReviewLoading(false); }
  };
  return (
    <Drawer title={user.displayName} label={t('admin.users.detailsFor', { name: user.displayName })} onClose={onClose}>
      <div className="cx-drawer-identity">
        <Avatar user={{ id: user.id, avatar: { initials: user.initials, photoUrl: user.photoUrl ?? null } }} size="md" />
        <p className="cx-drawer-name">{user.displayName}</p>
        <span className="cx-muted">{user.email}</span>
        <UserStatus user={user} />
      </div>
      <dl className="cx-adm-facts">
        <dt>{t('admin.users.created')}</dt>
        <dd>{formatDateTime(user.createdAtUtc, i18n.language)}</dd>
        <dt>{t('admin.users.lastSignIn')}</dt>
        <dd>{user.lastSignInAtUtc ? formatDateTime(user.lastSignInAtUtc, i18n.language) : t('admin.never')}</dd>
        {user.twoStep && (
          <>
            <dt>{t('admin.users.twoStep.title')}</dt>
            <dd>{t(`admin.users.twoStep.${user.twoStep}`)}</dd>
          </>
        )}
        <dt>{t('admin.users.columns.sessions')}</dt>
        <dd>{user.activeSessions}</dd>
        <dt>{t('admin.users.columns.organizations')}</dt>
        <dd>{user.organizations}</dd>
      </dl>
      {canReadPermissions && <section className="cx-adm-access-review" aria-label={t('admin.users.accessReview.title')}>
        <button type="button" className="btn btn-outline-secondary" aria-expanded={reviewOpen} onClick={() => void loadReview()}>
          {reviewOpen ? t('admin.users.accessReview.hide') : t('admin.users.accessReview.show')}
        </button>
        {reviewOpen && <div className="cx-adm-access-review-content" aria-live="polite">
          {reviewLoading && <p className="cx-muted">{t('admin.users.accessReview.loading')}</p>}
          {reviewError && <p role="alert" className="text-danger">{t('admin.users.accessReview.error')}</p>}
          {reviewContexts.length > 1 && <label className="cx-adm-field-label">{t('admin.users.accessReview.context')}
            <select className="form-select" value={reviewContext ? `${reviewContext.scope}:${reviewContext.organizationId ?? ''}:${reviewContext.workspaceId ?? ''}` : ''}
              onChange={event => {
                const selected = reviewContexts.find(context => `${context.scope}:${context.organizationId ?? ''}:${context.workspaceId ?? ''}` === event.target.value);
                if (selected) void loadReview(selected);
              }}>
              {reviewContexts.map(context => <option key={`${context.scope}:${context.organizationId ?? ''}:${context.workspaceId ?? ''}`} value={`${context.scope}:${context.organizationId ?? ''}:${context.workspaceId ?? ''}`}>{context.name}</option>)}
            </select>
          </label>}
          {review && <>
            <h3>{t('admin.users.accessReview.groups')}</h3>
            {review.groups.length === 0 ? <p className="cx-muted">{t('admin.users.accessReview.noGroups')}</p> : <ul>
              {review.groups.map(group => <li key={group.id}><strong>{group.name}</strong> <span className="cx-muted">({group.scope})</span> - {group.roles.length ? group.roles.join(', ') : t('admin.users.accessReview.noRoles')}</li>)}
            </ul>}
            <h3>{t('admin.users.accessReview.permissions')}</h3>
            <ul className="cx-adm-access-permissions">
              {review.permissions.map(permission => <li key={permission.key}>
                <span><code>{permission.key}</code></span>
                <Status tone={permission.outcome === 'allowed' ? 'good' : permission.outcome === 'denied' ? 'bad' : 'neutral'}>{t(`admin.users.accessReview.outcomes.${permission.outcome}`)}</Status>
                <small>{permission.decisions.join('; ') || t(`admin.users.accessReview.sources.${permission.source}`)}</small>
              </li>)}
            </ul>
          </>}
        </div>}
      </section>}
      {canManage && (
        <div className="cx-drawer-actions">
          {user.activeSessions > 0 && <button type="button" className="btn btn-outline-secondary" onClick={() => actions.signOut(user)}>{t('admin.users.signOut')}</button>}
          {(user.twoStep === 'on' || user.twoStep === 'passkey') && !self && <button type="button" className="btn btn-outline-secondary" onClick={() => actions.resetTwoStep(user)}>{t('admin.users.twoStep.reset')}</button>}
          {!user.emailConfirmed && (
            <>
              <button type="button" className="btn btn-outline-secondary" onClick={() => actions.confirm(user)}>{t('admin.users.confirm')}</button>
              <button type="button" className="btn btn-outline-secondary" onClick={() => actions.resend(user)}>{t('admin.users.resend')}</button>
            </>
          )}
          {user.disabled ? (
            <button type="button" className="btn btn-outline-primary" onClick={() => actions.enable(user)}>{t('admin.users.enableAccount')}</button>
          ) : (
            !self && <button type="button" className="btn btn-outline-danger" onClick={() => actions.disable(user)}>{t('admin.users.disableAccount')}</button>
          )}
          {!self && <button type="button" className="btn btn-danger" onClick={() => actions.remove(user)}>{t('admin.users.deleteAccount')}</button>}
        </div>
      )}
    </Drawer>
  );
}
