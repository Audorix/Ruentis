import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { NavIcon, type NavIconName } from '../../shared/components/NavIcon';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import type { Tab } from './adminRoute';
import { AppCrashesPanel } from './AppCrashesPanel';
import { ModulesPanel } from './ModulesPanel';
import { RecoveryPanel } from './RecoveryPanel';
import { AdminLink, Banner, databaseName, Footnote, IconTile, Loading, PageHead, Panel, Status, useLoad } from './ui';

/** What needs attention first, then the counts, the providers in use, backups, crashes and shortcuts. */
export function OverviewPage({ available, canManage }: { available: readonly Tab[]; canManage: boolean }) {
  const { t } = useTranslation();
  const { data, error } = useLoad(api.getOverview, []);
  const go = (label: string) => <>{label}<NavIcon name="arrow-right" size={16} /></>;
  const provider = (icon: NavIconName, name: string, value: ReactNode, key: string, link: string, label: string) => (
    <li className="cx-adm-row">
      <IconTile icon={icon} tone="neutral" />
      <span className="cx-adm-row-copy"><strong>{name}</strong><small>{value}</small></span>
      <AdminLink tab="providers" params={{ provider: key }} available={available} label={label}>{go(link)}</AdminLink>
    </li>
  );
  const shortcuts: { tab: Tab; icon: NavIconName; title: string; text: string }[] = [
    { tab: 'roles', icon: 'shield', title: t('admin.overview.rolesTitle'), text: t('admin.overview.rolesText') },
    { tab: 'settings', icon: 'sliders', title: t('admin.tabs.settings'), text: t('admin.overview.settingsText') },
    { tab: 'audit', icon: 'list', title: t('admin.tabs.audit'), text: t('admin.overview.auditText') },
  ];
  return (
    <section aria-labelledby="admin-overview-title">
      <PageHead id="admin-overview-title" title={t('admin.overview.title')} subtitle={t('admin.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {!data ? (error === null && <Loading />) : (
        <div className="cx-adm-stack">
          {!data.scanningEnabled && (
            <Banner tone="warn" title={t('admin.overview.scanningOffTitle')} action={(
              <AdminLink tab="providers" params={{ provider: 'scanning' }} available={available} className="btn btn-sm">{go(t('admin.providers.reviewScanning'))}</AdminLink>
            )}>{t('admin.overview.scanningOffText')}</Banner>
          )}
          {data.restartRequiredFor.length > 0 && (
            <Banner tone="info">{t('admin.restartPending', { groups: data.restartRequiredFor.map((g) => t(`admin.providers.${g}`)).join(', ') })}</Banner>
          )}
          <div className="cx-adm-metrics">
            <Metric icon="people" label={t('admin.overview.users')} value={String(data.users)}
              hint={data.disabledUsers ? t('admin.overview.disabled', { count: data.disabledUsers }) : undefined}
              link={<AdminLink tab="users" available={available}>{go(t('admin.overview.manageUsers'))}</AdminLink>} />
            <Metric icon="building" label={t('admin.overview.organizations')} value={String(data.organizations)}
              link={<AdminLink tab="organizations" available={available}>{go(t('admin.overview.manageOrganizations'))}</AdminLink>} />
            <Metric icon="door" label={t('admin.overview.registration')} value={t(`admin.registrationModes.${data.registrationMode}`)}
              link={<AdminLink tab="settings" available={available}>{go(t('admin.overview.reviewRegistration'))}</AdminLink>} />
          </div>
          <div className="cx-adm-columns">
            <Panel title={t('admin.overview.providersTitle')} subtitle={t('admin.overview.providersSubtitle')}
              action={<AdminLink tab="providers" available={available}>{go(t('admin.overview.providerSettings'))}</AdminLink>}>
              <ul className="cx-adm-rows">
                {provider('database', t('admin.overview.database'), databaseName(data.databaseProvider), 'database',
                  t('admin.overview.viewProvider'), t('admin.overview.viewProviderNamed', { name: t('admin.overview.database') }))}
                {provider('folder', t('admin.overview.storage'), data.storageProvider, 'storage',
                  t('admin.overview.viewProvider'), t('admin.overview.viewProviderNamed', { name: t('admin.overview.storage') }))}
                {provider('shield', t('admin.overview.scanning'), <Status tone={data.scanningEnabled ? 'neutral' : 'warn'}>{t(data.scanningEnabled ? 'admin.on' : 'admin.off')}</Status>, 'scanning',
                  t('admin.overview.configure'), t('admin.overview.configureScanning'))}
              </ul>
            </Panel>
            <Panel title={t('admin.overview.detailsTitle')}
              action={<AdminLink tab="settings" available={available}>{go(t('admin.overview.applicationSettings'))}</AdminLink>}>
              <dl className="cx-adm-facts">
                <dt>{t('admin.overview.environment')}</dt>
                <dd>{data.environment}</dd>
                <dt>{t('admin.overview.version')}</dt>
                <dd>{data.version}</dd>
                <dt>{t('admin.overview.registration')}</dt>
                <dd>{t(`admin.registrationModes.${data.registrationMode}`)}</dd>
              </dl>
            </Panel>
          </div>
          <ModulesPanel />
          <RecoveryPanel />
          <AppCrashesPanel canManage={canManage} />
          {shortcuts.some((item) => available.includes(item.tab)) && (
            <div>
              <h2 className="cx-adm-subheading">{t('admin.overview.shortcutsTitle')}</h2>
              <div className="cx-adm-shortcuts">
                {shortcuts.map((item) => (
                  <AdminLink key={item.tab} tab={item.tab} available={available} className="cx-adm-shortcut">
                    <IconTile icon={item.icon} />
                    <span className="cx-adm-row-copy"><strong>{item.title}</strong><small>{item.text}</small></span>
                    <NavIcon name="arrow-right" size={18} />
                  </AdminLink>
                ))}
              </div>
            </div>
          )}
          <Footnote>{t('admin.overview.footnote')}</Footnote>
        </div>
      )}
    </section>
  );
}

function Metric({ icon, label, value, hint, link }: { icon: NavIconName; label: string; value: string; hint?: string | undefined; link: ReactNode }) {
  return (
    <div className="cx-adm-panel cx-adm-metric">
      <IconTile icon={icon} />
      <div>
        <span>{label}</span>
        <strong>{value}</strong>
        {hint && <small>{hint}</small>}
        {link}
      </div>
    </div>
  );
}
