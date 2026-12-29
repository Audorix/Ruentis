import { useCallback, useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, setNavigationGuard } from '../../app/router';
import { trapTab, useConfirm } from '../../shared/components/ConfirmDialog';
import { NavIcon, type NavIconName } from '../../shared/components/NavIcon';
import { Pagination } from '../../shared/components/Pagination';
import { adminUrl, type Tab } from './adminRoute';

/** The parts the administration pages share (redesign 2026-12). */

export type Tone = 'good' | 'warn' | 'bad' | 'info' | 'neutral';

/** Loads data once and on demand; errors are shown in the section. */
export function useLoad<T>(load: () => Promise<T>, deps: readonly unknown[]) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<unknown>(null);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const reload = useCallback(() => {
    setError(null);
    load().then(setData, setError);
  }, deps);
  useEffect(reload, [reload]);
  return { data, setData, error, setError, reload };
}

export function Loading() {
  const { t } = useTranslation();
  return <p className="cx-muted cx-adm-loading">{t('auth.working')}</p>;
}

/** The title of a page, with its number of entries, and the page's own actions. */
export function PageHead({ id, title, count, subtitle, actions }: { id: string; title: string; count?: number | undefined; subtitle: string; actions?: ReactNode }) {
  return (
    <header className="cx-adm-head">
      <div>
        <h1 id={id}>
          {title}
          {count !== undefined && <> <span className="cx-adm-count">{count}</span></>}
        </h1>
        <p>{subtitle}</p>
      </div>
      {actions && <div className="cx-adm-actions">{actions}</div>}
    </header>
  );
}

const toneIcons: Record<Tone, NavIconName> = { good: 'check', warn: 'alert', bad: 'close', info: 'clock', neutral: 'minus' };

/** A state in words, with an icon: never by colour alone. */
export function Status({ tone, children }: { tone: Tone; children: ReactNode }) {
  return (
    <span className={`cx-adm-status is-${tone}`}>
      <NavIcon name={toneIcons[tone]} size={14} />
      <span>{children}</span>
    </span>
  );
}

export function IconTile({ icon, tone, large }: { icon: NavIconName; tone?: Tone | 'accent'; large?: boolean }) {
  return <span className={`cx-adm-symbol is-${tone ?? 'accent'}${large ? ' is-large' : ''}`} aria-hidden="true"><NavIcon name={icon} size={large ? 26 : 19} /></span>;
}

/** Something to know (info) or to act on (warn, a note for assistive technology). */
export function Banner({ tone, title, children, action }: { tone: 'warn' | 'bad' | 'info'; title?: string; children: ReactNode; action?: ReactNode }) {
  return (
    <div className={`cx-adm-banner is-${tone}`} role={tone === 'info' ? undefined : 'note'}>
      <NavIcon name={tone === 'info' ? 'info' : 'alert'} size={20} />
      <span className="cx-adm-banner-text">
        {title && <strong>{title}</strong>}
        <span>{children}</span>
      </span>
      {action}
    </div>
  );
}

export function Panel({ title, subtitle, action, children }: { title: string; subtitle?: string; action?: ReactNode; children: ReactNode }) {
  const id = useId();
  return (
    <section className="cx-adm-panel" aria-labelledby={id}>
      <div className="cx-adm-panel-head">
        <div>
          <h2 id={id}>{title}</h2>
          {subtitle && <p>{subtitle}</p>}
        </div>
        {action}
      </div>
      {children}
    </section>
  );
}

export function EmptyState({ icon, title, text, action }: { icon: NavIconName; title: string; text?: string | undefined; action?: ReactNode }) {
  return (
    <div className="cx-adm-empty" role="status">
      <IconTile icon={icon} tone="neutral" large />
      <strong>{title}</strong>
      {text && <p>{text}</p>}
      {action}
    </div>
  );
}

export function SearchBox({ id, label, value, onChange }: { id?: string; label: string; value: string; onChange: (value: string) => void }) {
  return (
    <label className="cx-search-field cx-adm-search">
      <NavIcon name="search" size={17} />
      <span className="visually-hidden">{label}</span>
      <input id={id} className="form-control" type="search" placeholder={label} value={value} onChange={(e) => onChange(e.target.value)} />
    </label>
  );
}

export function Footnote({ icon = 'info', children }: { icon?: NavIconName; children: ReactNode }) {
  return <p className="cx-adm-footnote"><NavIcon name={icon} size={16} /><span>{children}</span></p>;
}

/** Pages of one page or one entry: ordinary links, so each has its own address. */
export function TabLinks({ label, items }: { label: string; items: { to: string; label: string; current: boolean }[] }) {
  return (
    <nav className="cx-adm-tabs" aria-label={label}>
      {items.map((item) => <Link key={item.to} to={item.to} aria-current={item.current ? 'page' : undefined}>{item.label}</Link>)}
    </nav>
  );
}

/** An entry of the list on the left of a list-and-details page. */
export function ExplorerLink({ to, icon, tone = 'neutral', name, text, status, trail, current }: {
  to: string; icon: NavIconName; tone?: Tone; name: string; text?: ReactNode; status?: ReactNode; trail?: ReactNode; current: boolean;
}) {
  return (
    <Link to={to} className="cx-adm-item" aria-current={current ? 'true' : undefined}>
      <IconTile icon={icon} tone={tone} />
      <span className="cx-adm-item-copy">
        <strong>{name}</strong>
        {text && <small>{text}</small>}
        {status}
      </span>
      {trail ?? <NavIcon name="chevron-right" size={16} />}
    </Link>
  );
}

/** The heading of the details on the right, with the way back to the list on phones. */
export function DetailHead({ id, icon, title, text, status, back }: { id: string; icon: NavIconName; title: string; text?: string | undefined; status?: ReactNode; back: { to: string; label: string } }) {
  return (
    <>
      <Link to={back.to} className="cx-adm-back"><NavIcon name="chevron-left" size={16} />{back.label}</Link>
      <div className="cx-adm-detail-head">
        <IconTile icon={icon} large />
        <div>
          <h2 id={id}>{title}</h2>
          {text && <p>{text}</p>}
        </div>
        {status}
      </div>
    </>
  );
}

/** Where a value comes from; a locked one can only be changed there. */
export function SourceTag({ source, locked }: { source: string; locked: boolean }) {
  const { t } = useTranslation();
  const name = t(`admin.sources.${source}`, { defaultValue: source });
  return (
    <span className={`cx-adm-source${locked ? ' is-locked' : ''}`}>
      {locked && <NavIcon name="lock" size={13} />}
      {locked ? t('admin.lockedHint', { source: name }) : name}
    </span>
  );
}

/** Always in reach below the fields: whether something is unsaved, and what to do about it. */
export function ActionBar({ changed, message, children }: { changed: boolean; message: string; children: ReactNode }) {
  return (
    <div className="cx-adm-actionbar">
      <span className={`cx-adm-actionbar-state${changed ? ' is-changed' : ''}`} role="status">
        <NavIcon name={changed ? 'edit' : 'check'} size={16} />
        {message}
      </span>
      <div className="cx-adm-actions">{children}</div>
    </div>
  );
}

/** "Showing 1–8 of 301 users", page size and page numbers under a table paged by the server. */
export const pageSizes = [8, 25, 50] as const;

export function PageFooter({ skip, take, total, noun, onSkip, onTake }: {
  skip: number;
  take: number;
  total: number;
  noun: 'users' | 'organizations' | 'events';
  onSkip: (skip: number) => void;
  onTake: (take: number) => void;
}) {
  const { t } = useTranslation();
  const pages = Math.max(1, Math.ceil(total / take));
  return (
    <div className="cx-table-footer cx-adm-pager">
      <span className="cx-muted">{t(`admin.showing.${noun}`, { from: total === 0 ? 0 : skip + 1, to: Math.min(skip + take, total), count: total })}</span>
      <div className="cx-table-paging">
        <label className="visually-hidden" htmlFor={`admin-${noun}-page-size`}>{t('contacts.perPageLabel')}</label>
        <select id={`admin-${noun}-page-size`} className="form-select form-select-sm" value={take} onChange={(e) => onTake(Number(e.target.value))}>
          {pageSizes.map((size) => <option key={size} value={size}>{t('contacts.perPage', { count: size })}</option>)}
        </select>
        {pages > 1 && <Pagination page={Math.floor(skip / take) + 1} pages={pages} onPage={(page) => onSkip((page - 1) * take)} />}
      </div>
    </div>
  );
}

/** A modal side panel: Escape, the close button or the backdrop close it; focus returns where it was. */
export function Drawer({ title, label, onClose, children }: { title: string; label: string; onClose: () => void; children: ReactNode }) {
  const { t } = useTranslation();
  const close = useRef<HTMLButtonElement>(null);
  const opener = useRef<Element | null>(null);
  useEffect(() => {
    opener.current = document.activeElement;
    close.current?.focus();
    return () => (opener.current as HTMLElement | null)?.focus?.();
  }, []);
  return (
    <div className="cx-drawer-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <aside className="cx-drawer cx-adm-drawer" role="dialog" aria-modal="true" aria-label={label}
        onKeyDown={(e) => { if (e.key === 'Escape') onClose(); else trapTab(e); }}>
        <div className="cx-drawer-header">
          <h2 className="cx-drawer-title text-truncate">{title}</h2>
          <button ref={close} type="button" className="cx-tool" onClick={onClose} title={t('admin.close')}>
            <NavIcon name="close" size={18} />
            <span className="visually-hidden">{t('admin.close')}</span>
          </button>
        </div>
        {children}
      </aside>
    </div>
  );
}

/**
 * While something is unsaved: asks before another page opens (links, back, forward) and lets the
 * browser ask before the window closes. <c>allows</c> names addresses that keep the changes.
 * <c>leave</c> asks the same question for a switch inside the page. Render <c>dialog</c>.
 */
export function useUnsavedGuard(dirty: boolean, allows?: (query: URLSearchParams) => boolean): { leave: () => Promise<boolean>; dialog: ReactNode } {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const rule = useRef(allows);
  useEffect(() => {
    rule.current = allows;
  });
  const question = useCallback(
    () => confirm({ title: t('admin.unsaved.title'), text: t('admin.unsaved.text'), confirmLabel: t('admin.unsaved.discard'), keepLabel: t('admin.unsaved.keep') }),
    [confirm, t],
  );
  useEffect(() => {
    if (!dirty) return;
    setNavigationGuard((to) => {
      const url = new URL(to, window.location.origin);
      return url.pathname === '/admin' && rule.current?.(url.searchParams) ? null : question();
    });
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => {
      setNavigationGuard(null);
      window.removeEventListener('beforeunload', warn);
    };
  }, [dirty, question]);
  return { leave: () => (dirty ? question() : Promise.resolve(true)), dialog };
}

/** A link to an administration page, shown only when the caller may open it. */
export function AdminLink({ tab, params, available, className = 'cx-adm-link', label, children }: {
  tab: Tab; params?: Record<string, string>; available: readonly Tab[]; className?: string; label?: string; children: ReactNode;
}) {
  if (!available.includes(tab)) return null;
  return <Link to={adminUrl(tab, params)} className={className} aria-label={label}>{children}</Link>;
}

export const initialsOf = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0]!.toUpperCase()).join('') || '?';

/** The product's own spelling of the database engines the API names by provider key. */
export const databaseName = (provider: string) => ({ sqlite: 'SQLite', postgresql: 'PostgreSQL' } as Record<string, string>)[provider.toLowerCase()] ?? provider;
