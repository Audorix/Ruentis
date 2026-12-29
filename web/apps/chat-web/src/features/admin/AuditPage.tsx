import { Fragment, useEffect, useState } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Link } from '../../app/router';
import { Avatar } from '../../shared/components/Avatar';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon, type NavIconName } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { Banner, EmptyState, IconTile, initialsOf, Loading, PageFooter, PageHead, pageSizes, SearchBox, useLoad } from './ui';

const auditCategories = ['', 'auth.', 'contacts.', 'conversation.', 'admin.user.', 'admin.organization.', 'organization.', 'admin.settings.', 'admin.provider.', 'admin.demo_data.', 'admin.search.', 'retention.'] as const;

/** "admin.user.disabled" → "User disabled"; translated where a text exists. */
function auditTitle(action: string, t: TFunction): string {
  const parts = action.split('.');
  const words = (parts[0] === 'admin' || parts[0] === 'auth' ? parts.slice(1) : parts).join(' ').replace(/_/g, ' ');
  const fallback = words.charAt(0).toUpperCase() + words.slice(1);
  return t(`admin.audit.actions.${action.replace(/\./g, '_')}`, { defaultValue: fallback });
}

function auditIcon(action: string): NavIconName {
  if (action.startsWith('auth.sign')) return 'door';
  if (action.startsWith('auth.') || action.startsWith('admin.user.')) return 'user';
  if (action.includes('demo_data')) return 'database';
  if (action.includes('organization')) return 'building';
  if (action.startsWith('admin.settings.')) return 'settings';
  if (action.startsWith('admin.provider.')) return 'layers';
  if (action.startsWith('admin.search.')) return 'search';
  if (action.startsWith('retention.')) return 'clock';
  if (action.startsWith('contacts.')) return 'people';
  return 'list';
}

/** Administrative and security events, newest first, with everything that was recorded about one. */
export function AuditPage() {
  const { t, i18n } = useTranslation();
  const [text, setText] = useState('');
  const [search, setSearch] = useState('');
  const [action, setAction] = useState<string>('');
  const [outcome, setOutcome] = useState<'all' | 'success' | 'failure'>('all');
  const [from, setFrom] = useState<string | undefined>(undefined);
  const [to, setTo] = useState<string | undefined>(undefined);
  const [order, setOrder] = useState<'newest' | 'oldest'>('newest');
  const [skip, setSkip] = useState(0);
  const [take, setTake] = useState<number>(pageSizes[0]);
  const [open, setOpen] = useState<string | null>(null);
  const [retention, setRetention] = useState<number | null>(null);
  const { data, error, reload } = useLoad(
    () => api.getAuditPage({
      q: search, action, succeeded: outcome === 'all' ? null : outcome === 'success',
      from: from ? new Date(`${from}T00:00:00`).toISOString() : null, to: to ? new Date(`${to}T23:59:59.999`).toISOString() : null,
      order, skip, take,
    }),
    [search, action, outcome, from, to, order, skip, take],
  );

  useEffect(() => {
    api.getSettings().then((all) => {
      const days = all.find((s) => s.key === 'Audit:RetentionDays')?.value;
      setRetention(typeof days === 'number' ? days : null);
    }, () => setRetention(null));
  }, []);

  const change = <T,>(set: (value: T) => void) => (value: T) => {
    setSkip(0);
    set(value);
  };
  const filtered = search !== '' || action !== '' || outcome !== 'all' || !!from || !!to;
  const clear = () => {
    setText('');
    setSearch('');
    setAction('');
    setOutcome('all');
    setFrom(undefined);
    setTo(undefined);
    setSkip(0);
  };
  const range = from || to ? dateRangeText(from, to, i18n.language, t) : t('admin.audit.anyTime');

  return (
    <section aria-labelledby="admin-audit-title">
      <PageHead id="admin-audit-title" title={t('admin.tabs.audit')} subtitle={t('admin.audit.subtitle')} actions={(
        <button type="button" className="btn btn-outline-secondary cx-icon-button" onClick={reload}>
          <NavIcon name="refresh" size={17} />
          {t('admin.audit.refresh')}
        </button>
      )} />
      <Banner tone="info">{t('admin.audit.intro')}</Banner>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="cx-adm-panel">
      <form className="cx-adm-toolbar" role="search" onSubmit={(e) => { e.preventDefault(); setSkip(0); setSearch(text.trim()); }}>
        <SearchBox label={t('admin.audit.searchLabel')} value={text} onChange={setText} />
        <button type="submit" className="btn btn-primary">{t('admin.search')}</button>
      </form>
      <div className="cx-adm-toolbar">
        <label className="visually-hidden" htmlFor="audit-action">{t('admin.audit.action')}</label>
        <select id="audit-action" className="form-select" value={action} onChange={(e) => change(setAction)(e.target.value)}>
          {auditCategories.map((c) => <option key={c} value={c}>{t(`admin.audit.categories.${c ? c.replace(/\./g, '_').replace(/_$/, '') : 'all'}`)}</option>)}
        </select>
        <label className="visually-hidden" htmlFor="audit-outcome">{t('admin.audit.outcome')}</label>
        <select id="audit-outcome" className="form-select" value={outcome} onChange={(e) => change(setOutcome)(e.target.value as typeof outcome)}>
          {(['all', 'success', 'failure'] as const).map((o) => <option key={o} value={o}>{t(`admin.audit.outcomes.${o}`)}</option>)}
        </select>
        <details className="cx-adm-range">
          <summary aria-label={t('admin.audit.dates')}>
            <NavIcon name="calendar" size={18} />
            <span>{range}</span>
            <NavIcon name="chevron-down" size={16} />
          </summary>
          <div className="cx-adm-range-panel">
            <DateFilter label={t('search.after')} value={from} onChange={change(setFrom)} />
            <DateFilter label={t('search.before')} value={to} onChange={change(setTo)} />
          </div>
        </details>
        {filtered && <button type="button" className="btn btn-link cx-adm-link" onClick={clear}>{t('search.clearFilters')}</button>}
        <span className="ms-auto">
          <label className="visually-hidden" htmlFor="audit-order">{t('admin.sortLabel')}</label>
          <select id="audit-order" className="form-select" value={order} onChange={(e) => change(setOrder)(e.target.value as typeof order)}>
            <option value="newest">{t('activity.order.newest')}</option>
            <option value="oldest">{t('activity.order.oldest')}</option>
          </select>
        </span>
      </div>
      {!data ? (
        error === null && <Loading />
      ) : data.items.length === 0 ? (
        <EmptyState icon="list" title={t('admin.none')} text={t('admin.empty.filters')} />
      ) : (
        <>
          <table className="cx-table cx-adm-table cx-audit-table">
            <thead>
              <tr>
                <th scope="col">{t('admin.audit.when')}</th>
                <th scope="col">{t('admin.audit.event')}</th>
                <th scope="col">{t('admin.audit.actor')}</th>
                <th scope="col">{t('admin.audit.target')}</th>
                <th scope="col"><span className="visually-hidden">{t('admin.audit.details')}</span></th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((e) => {
                const expanded = open === e.id;
                const actor = e.actorName ?? (e.actorUserId ? t('admin.audit.deletedUser') : t('admin.audit.anonymous'));
                const when = new Date(e.occurredAtUtc);
                return (
                  <Fragment key={e.id}>
                    <tr className={`${expanded ? 'is-open' : ''}${e.succeeded ? '' : ' is-failure'}`}>
                      <td data-label={t('admin.audit.when')}>
                        <span className="d-block">{when.toLocaleDateString(i18n.language, { day: 'numeric', month: 'short', year: 'numeric' })}</span>
                        <span className="cx-muted small">{when.toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' })}</span>
                      </td>
                      <td data-label={t('admin.audit.event')}>
                        <span className="cx-audit-event">
                          <IconTile icon={auditIcon(e.action)} tone="neutral" />
                          <span className="min-w-0">
                            <strong className="d-block">
                              {auditTitle(e.action, t)}
                              {!e.succeeded && <span className="cx-adm-pill is-bad ms-2">{t('admin.audit.failed')}</span>}
                            </strong>
                            <code className="cx-muted small">{e.action}</code>
                          </span>
                        </span>
                      </td>
                      <td data-label={t('admin.audit.actor')}>
                        <span className="cx-adm-person">
                          <Avatar user={{ id: e.actorUserId ?? 'anonymous', avatar: { initials: initialsOf(actor), photoUrl: e.actorPhotoUrl ?? null } }} size="sm" />
                          <span className="text-truncate">{actor}</span>
                        </span>
                      </td>
                      <td data-label={t('admin.audit.target')} className="text-truncate">
                        {e.targetType ? `${e.targetType}${e.targetId ? ` · ${e.targetId.slice(0, 8)}…` : ''}` : t('admin.audit.installation')}
                      </td>
                      <td className="cx-table-actions">
                        <button type="button" className="cx-tool" aria-expanded={expanded} onClick={() => setOpen(expanded ? null : e.id)}
                          title={t(expanded ? 'admin.audit.hideDetails' : 'admin.audit.showDetails')}>
                          <NavIcon name={expanded ? 'chevron-down' : 'chevron-right'} size={18} />
                          <span className="visually-hidden">{t(expanded ? 'admin.audit.hideDetails' : 'admin.audit.showDetails')}</span>
                        </button>
                      </td>
                    </tr>
                    {expanded && (
                      <tr className="cx-audit-details-row">
                        <td colSpan={5}>
                          <AuditDetails entry={e} actor={actor} />
                        </td>
                      </tr>
                    )}
                  </Fragment>
                );
              })}
            </tbody>
          </table>
          {data.total !== null && (
            <PageFooter noun="events" skip={skip} take={take} total={data.total} onSkip={setSkip} onTake={(size) => { setSkip(0); setTake(size); }} />
          )}
        </>
      )}
      {retention !== null && (
        <p className="cx-adm-retention">
          {t('admin.audit.retention', { count: retention })}
          <Link to="/admin?tab=settings&group=audit" className="cx-adm-link">{t('admin.audit.manageRetention')}<NavIcon name="arrow-right" size={16} /></Link>
        </p>
      )}
      </div>
    </section>
  );
}

function AuditDetails({ entry, actor }: { entry: api.AuditEntry; actor: string }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  let details: string | null = entry.details;
  try {
    if (details) details = Object.entries(JSON.parse(details) as Record<string, unknown>).map(([k, v]) => `${k}: ${typeof v === 'object' ? JSON.stringify(v) : String(v)}`).join(' · ');
  } catch {
    // Not JSON: shown as recorded.
  }
  return (
    <dl className="cx-audit-details">
      <div>
        <dt>{t('admin.audit.action')}</dt>
        <dd><code>{entry.action}</code></dd>
        <dt>{t('admin.audit.targetType')}</dt>
        <dd><code>{entry.targetType ?? '—'}</code></dd>
      </div>
      <div>
        <dt>{t('admin.audit.actor')}</dt>
        <dd><code>{actor}</code></dd>
        <dt>{t('admin.audit.targetId')}</dt>
        <dd>
          <code className="text-break">{entry.targetId ?? '—'}</code>
          {entry.targetId && navigator.clipboard && (
            <button type="button" className="cx-tool ms-1" title={t(copied ? 'admin.audit.copied' : 'admin.audit.copy')}
              onClick={() => void navigator.clipboard.writeText(entry.targetId!).then(() => setCopied(true), () => undefined)}>
              <NavIcon name={copied ? 'check' : 'copy'} size={16} />
              <span className="visually-hidden">{t(copied ? 'admin.audit.copied' : 'admin.audit.copy')}</span>
            </button>
          )}
        </dd>
      </div>
      <div>
        <dt>{t('admin.audit.source')}</dt>
        <dd><code>{entry.ipAddress ?? '—'}</code></dd>
        <dt>{t('admin.audit.additional')}</dt>
        <dd>{details || t('admin.audit.noDetails')}</dd>
      </div>
    </dl>
  );
}

/** "23–24 Nov 2026", "From 1 Nov 2026" or "Until 24 Nov 2026". */
function dateRangeText(from: string | undefined, to: string | undefined, language: string, t: TFunction): string {
  const format = new Intl.DateTimeFormat(language, { day: 'numeric', month: 'short', year: 'numeric' });
  const day = (value: string) => new Date(`${value}T00:00:00`);
  if (from && to) return format.formatRange(day(from), day(to));
  if (from) return t('search.sinceDate', { date: format.format(day(from)) });
  return t('search.untilDate', { date: format.format(day(to!)) });
}

/** A date field that applies its value only once the year is complete. */
function DateFilter({ label, value, onChange }: { label: string; value: string | undefined; onChange: (value: string | undefined) => void }) {
  const [draft, setDraft] = useState(value ?? '');
  useEffect(() => setDraft(value ?? ''), [value]);
  return (
    <label className="cx-search-filter">
      <span>{label}</span>
      <input className="form-control" type="date" value={draft} onChange={(e) => {
        const next = e.target.value;
        setDraft(next);
        if (next === '') onChange(undefined);
        else if (Number(next.slice(0, 4)) >= 1900) onChange(next);
      }} />
    </label>
  );
}
