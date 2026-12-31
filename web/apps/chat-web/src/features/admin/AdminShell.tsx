import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from '../../app/router';
import { NavIcon, type NavIconName } from '../../shared/components/NavIcon';
import { trapTab } from '../../shared/components/ConfirmDialog';
import { currentResolvedTheme } from '../../shared/theme';
import { useAuth } from '../auth/AuthContext';
import { savePreferences } from '../auth/authApi';
import { useNotifications } from '../notifications/NotificationsContext';
import * as api from './adminApi';
import { adminUrl, tabGroups, type Tab } from './adminRoute';
import { modulePageUrl, type ModulePage } from './modules';

const tabIcons: Record<Tab, NavIconName> = {
  overview: 'grid', users: 'user', organizations: 'building', groups: 'people', roles: 'shield',
  providers: 'layers', branding: 'palette', settings: 'sliders', protection: 'lock', reports: 'flag', audit: 'list',
};

const collapsedKey = 'ruentis.admin.navCollapsed';
const readCollapsed = () => {
  try {
    return window.localStorage.getItem(collapsedKey) === '1';
  } catch {
    return false;
  }
};

/**
 * The frame of the administration (redesign 2026-12): the pages in three groups on the left (a
 * drawer on small screens), a bar with the place, the environment and the theme, and the page.
 */
export function AdminShell({ tab, modulePage, modulePages, available, readOnly, showInstallation, children }: {
  /** Null while a page of a module is open. */
  tab: Tab | null; modulePage: ModulePage | undefined; modulePages: readonly ModulePage[]; available: readonly Tab[]; readOnly: boolean; showInstallation: boolean; children: ReactNode;
}) {
  const { t } = useTranslation();
  const { openReports } = useNotifications();
  const [collapsed, setCollapsed] = useState(readCollapsed);
  const [open, setOpen] = useState(false);
  const [installation, setInstallation] = useState<api.AdminOverview | null>(null);
  const side = useRef<HTMLElement>(null);
  const menu = useRef<HTMLButtonElement>(null);
  const expand = useRef<HTMLButtonElement>(null);
  const content = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (showInstallation) api.getOverview().then(setInstallation, () => undefined);
  }, [showInstallation]);

  // Another page: the drawer closes, and the keyboard and screen readers start at the page.
  const current = modulePage?.script ?? tab;
  const shown = useRef(current);
  useEffect(() => {
    if (shown.current === current) return;
    shown.current = current;
    setOpen(false);
    content.current?.focus({ preventScroll: true });
    window.scrollTo?.(0, 0);
  }, [current]);
  useEffect(() => {
    if (open) side.current?.querySelector<HTMLElement>('a[aria-current]')?.focus();
  }, [open]);

  const close = () => {
    setOpen(false);
    menu.current?.focus();
  };
  const collapse = (value: boolean) => {
    setCollapsed(value);
    try {
      window.localStorage.setItem(collapsedKey, value ? '1' : '0');
    } catch {
      // Not remembered; it still applies now.
    }
    if (value) window.requestAnimationFrame(() => expand.current?.focus());
  };

  return (
    <div className={`cx-adm${collapsed ? ' is-collapsed' : ''}`}>
      {open && <div className="cx-adm-backdrop" onMouseDown={close} />}
      <aside ref={side} id="admin-navigation" className={`cx-adm-side${open ? ' is-open' : ''}`}
        onKeyDown={(e) => { if (!open) return; if (e.key === 'Escape') close(); else trapTab(e); }}>
        <div className="cx-adm-side-inner">
          <div className="cx-adm-brand">
            <span>
              <strong>{t('nav.brandName')}</strong>
              <small>{t('nav.brandBy')}</small>
            </span>
            <button type="button" className="cx-tool cx-adm-collapse" onClick={() => collapse(true)} title={t('admin.shell.collapse')}>
              <NavIcon name="panel" size={18} />
              <span className="visually-hidden">{t('admin.shell.collapse')}</span>
            </button>
            <button type="button" className="cx-tool cx-adm-close" onClick={close} title={t('admin.shell.closeMenu')}>
              <NavIcon name="close" size={18} />
              <span className="visually-hidden">{t('admin.shell.closeMenu')}</span>
            </button>
          </div>
          <p className="cx-adm-side-title">{t('admin.title')}</p>
          <nav aria-label={t('admin.sections')}>
            {tabGroups.map((group) => {
              const entries = group.tabs.filter((name) => available.includes(name));
              if (entries.length === 0) return null;
              return (
                <div key={group.key} role="group" aria-labelledby={`admin-nav-${group.key}`}>
                  <p id={`admin-nav-${group.key}`} className="cx-adm-side-group">{t(`admin.shell.groups.${group.key}`)}</p>
                  {entries.map((name) => (
                    <Link key={name} to={adminUrl(name)} aria-current={name === tab ? 'page' : undefined} onClick={() => { if (name === tab && open) close(); }}>
                      <NavIcon name={tabIcons[name]} size={18} />
                      <span>{t(`admin.tabs.${name}`)}</span>
                      {name === 'reports' && openReports.installation > 0 && (
                        <span className="cx-tab-count" aria-label={t('reporting.waiting', { count: openReports.installation })}>{openReports.installation}</span>
                      )}
                    </Link>
                  ))}
                </div>
              );
            })}
            {modulePages.length > 0 && (
              <div role="group" aria-labelledby="admin-nav-modules">
                <p id="admin-nav-modules" className="cx-adm-side-group">{t('admin.modules.title')}</p>
                {modulePages.map((page) => (
                  <Link key={page.script + page.name} to={modulePageUrl(page)} aria-current={page === modulePage ? 'page' : undefined} onClick={() => { if (page === modulePage && open) close(); }}>
                    <NavIcon name="layers" size={18} />
                    <span>{page.title}</span>
                  </Link>
                ))}
              </div>
            )}
          </nav>
        </div>
      </aside>
      <div className="cx-adm-main">
        <div className="cx-adm-topbar">
          <button ref={menu} type="button" className="cx-tool cx-adm-menu" aria-expanded={open} aria-controls="admin-navigation" onClick={() => setOpen(true)} title={t('admin.shell.openMenu')}>
            <NavIcon name="menu" size={20} />
            <span className="visually-hidden">{t('admin.shell.openMenu')}</span>
          </button>
          {collapsed && (
            <button ref={expand} type="button" className="cx-tool cx-adm-expand" onClick={() => collapse(false)} title={t('admin.shell.expand')}>
              <NavIcon name="panel" size={18} />
              <span className="visually-hidden">{t('admin.shell.expand')}</span>
            </button>
          )}
          <nav className="cx-adm-crumbs" aria-label={t('admin.shell.place')}>
            <span className="cx-adm-crumb-first">{t('nav.workspace')}</span>
            <NavIcon name="chevron-right" size={13} />
            <span>{t('admin.title')}</span>
            <NavIcon name="chevron-right" size={13} />
            <strong aria-current="page">{modulePage?.title ?? t(`admin.tabs.${tab}`)}</strong>
          </nav>
          <div className="cx-adm-topbar-end">
            {readOnly && <span className="cx-adm-pill">{t('admin.readOnly')}</span>}
            {installation && (
              <>
                <span className="cx-adm-pill cx-adm-environment">{installation.environment}</span>
                <span className="cx-adm-version">v{installation.version}</span>
              </>
            )}
            <ThemeButton />
          </div>
        </div>
        <div ref={content} className="cx-adm-content" tabIndex={-1}>{children}</div>
      </div>
    </div>
  );
}

/** Light or dark: the same choice as under My profile, saved to the account. */
function ThemeButton() {
  const { t } = useTranslation();
  const { setUser } = useAuth();
  const [busy, setBusy] = useState(false);
  const next = currentResolvedTheme() === 'dark' ? 'light' : 'dark';
  const label = t(`admin.shell.theme.${next}`);
  return (
    <button type="button" className="cx-tool" title={label} aria-disabled={busy}
      onClick={() => {
        // Not disabled meanwhile: that would take the keyboard focus away.
        if (busy) return;
        setBusy(true);
        savePreferences({ theme: next }).then(setUser, () => undefined).finally(() => setBusy(false));
      }}>
      <NavIcon name={next === 'light' ? 'sun' : 'moon'} size={18} />
      <span className="visually-hidden">{label}</span>
    </button>
  );
}
