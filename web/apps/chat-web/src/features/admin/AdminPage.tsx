import { useTranslation } from 'react-i18next';
import { useLocation } from '../../app/router';
import { FormAlert } from '../../shared/components/Field';
import { useAuth } from '../auth/AuthContext';
import { TwoStepRuleGate } from '../account/TwoStepRule';
import { RequireUser } from '../auth/RequireUser';
import './admin.css';
import { AdminShell } from './AdminShell';
import { tabPermission, tabs, type Tab } from './adminRoute';
import { AuditPage } from './AuditPage';
import { ModulePageView } from './ModulePageView';
import { findModulePage, getModules } from './modules';
import { BrandingPage } from './BrandingPage';
import { GroupsPage } from './GroupsPage';
import { OrganizationsPage } from './OrganizationsPage';
import { OverviewPage } from './OverviewPage';
import { ProvidersPage } from './providers/ProvidersPage';
import { ProtectionPage } from './ProtectionPage';
import { ReportsPage } from './ReportsPage';
import { RolesPage } from './RolesPage';
import { SettingsPage } from './SettingsPage';
import { UsersPage } from './UsersPage';
import { Loading, useLoad } from './ui';

/**
 * Installation administration. Pages and actions follow the signed-in user's permissions; the
 * server checks every call again. Each page has its own file here.
 */

/** Whether the user may open the administration at all (the navigation uses the same rule from app/navigationRules). */
export { canAdminister } from '../../app/navigationRules';

export function AdminPage() {
  return (
    <RequireUser>
      <Administration />
    </RequireUser>
  );
}

function Administration() {
  const { t } = useTranslation();
  const { user } = useAuth();
  const { query } = useLocation();
  const permissions = user?.permissions ?? [];
  const can = (permission: string) => permissions.includes(permission);
  const available = tabs.filter((tab) => can(tabPermission[tab]));
  const requested = query.get('tab') as Tab | null;
  const tab = requested && available.includes(requested) ? requested : available[0];
  // The server names only the pages this person may open.
  const { data: modules } = useLoad(getModules, []);
  const modulePages = modules?.pages ?? [];
  const modulePage = query.get('tab') === 'module' || !tab ? findModulePage(modulePages, query.get('page')) ?? (tab ? undefined : modulePages[0]) : undefined;

  if (!tab && !modulePage) {
    if (!modules && permissions.some((p) => p.startsWith('module.'))) return <Loading />;
    return (
      <section className="cx-card m-4">
        <h1 className="cx-card-title">{t('admin.title')}</h1>
        <FormAlert tone="danger">{t('admin.noAccess')}</FormAlert>
      </section>
    );
  }

  // Phase 156: administrators need two-step sign-in; the server refuses these pages until then.
  if (user!.twoStepRule?.administrationBlocked) return <TwoStepRuleGate scope="administration" />;

  const page = () => {
    if (modulePage) return <ModulePageView key={modulePage.script} page={modulePage} />;
    switch (tab) {
      case 'overview': return <OverviewPage available={available} canManage={can('installation.manage')} />;
      case 'users': return <UsersPage canManage={can('users.manage')} canReadPermissions={can('permissions.read')} currentUserId={user!.id} />;
      case 'organizations': return <OrganizationsPage canManage={can('organizations.manage')} />;
      case 'reports': return <ReportsPage />;
      case 'roles': return <RolesPage canManage={can('roles.manage') && can('permissions.manage') && can('permissions.read')} canAssignGroups={can('groups.manage') && can('roles.manage')} canReadPermissions={can('permissions.read')} />;
      case 'groups': return <GroupsPage canManage={can('groups.manage')} canAssignRoles={can('roles.manage')} />;
      case 'settings': return <SettingsPage canManage={can('settings.manage')} />;
      case 'providers': return <ProvidersPage canManage={can('providers.manage')} />;
      case 'branding': return <BrandingPage canManage={can('settings.manage')} />;
      case 'protection': return <ProtectionPage />;
      case 'audit': return <AuditPage />;
    }
  };
  return (
    <AdminShell tab={modulePage ? null : tab!} modulePage={modulePage} modulePages={modulePages} available={available} readOnly={!can('installation.manage') && !can('users.manage')} showInstallation={can('installation.read')}>
      {page()}
    </AdminShell>
  );
}
