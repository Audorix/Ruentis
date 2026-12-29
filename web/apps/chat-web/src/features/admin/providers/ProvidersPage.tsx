import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from '../../../app/router';
import { FormAlert } from '../../../shared/components/Field';
import { NavIcon } from '../../../shared/components/NavIcon';
import { errorMessage } from '../../auth/errors';
import * as api from '../adminApi';
import { adminUrl } from '../adminRoute';
import { Banner, DetailHead, EmptyState, ExplorerLink, Footnote, Loading, PageHead, SearchBox, Status, TabLinks, useLoad } from '../ui';
import { AiTranslationProviders } from './AiTranslationProviders';
import { DatabasePanel } from './DatabasePanel';
import { ProviderForm } from './ProviderForm';
import { SearchIndex } from './SearchIndex';
import { StorageMigration } from './StorageMigration';
import { providerCategories, providerEntries, providerIcons, stateTone, type ProviderEntry, type ProviderKey, type ProviderTest } from './providerState';

type Filter = 'all' | 'operational' | 'attention' | 'failed' | 'unverified';
const filters: Record<Filter, (entry: ProviderEntry) => boolean> = {
  all: () => true,
  operational: (entry) => entry.state === 'operational',
  attention: (entry) => entry.state === 'warning' || entry.state === 'restartRequired',
  failed: (entry) => entry.state === 'failed',
  unverified: (entry) => entry.state === 'notTested' || entry.state === 'notConfigured',
};
const filterTone = { all: null, operational: 'good', attention: 'warn', failed: 'bad', unverified: 'neutral' } as const;

/**
 * Providers (redesign 2026-12): the services in groups on the left, the selected one on the right.
 * The selection is part of the address. A service counts as operational only after a test here
 * succeeded with the saved values; choosing one is not proof that it works.
 */
export function ProvidersPage({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation();
  const { query } = useLocation();
  const overview = useLoad(api.getOverview, []);
  const { data, setData, error } = useLoad(api.getProviders, []);
  const search = useLoad(api.getSearchStatus, []);
  const profiles = useLoad(api.getAiTranslationProviders, []);
  const [tests, setTests] = useState<Partial<Record<ProviderKey, ProviderTest>>>({});
  const [find, setFind] = useState('');
  const [filter, setFilter] = useState<Filter>('all');
  const [closed, setClosed] = useState<readonly string[]>([]);

  const nameOf = (key: ProviderKey) => (key === 'database' ? t('admin.overview.database') : t(`admin.providers.${key}`));
  const entries = providerEntries({ overview: overview.data, groups: data ?? [], search: search.data, profiles: profiles.data, tests });
  const requested = query.get('provider');
  const order = providerCategories.flatMap((category) => category.providers).filter((key) => entries.some((entry) => entry.key === key));
  const selected = entries.find((entry) => entry.key === requested) ?? entries.find((entry) => entry.key === order[0]);
  const group = data?.find((g) => g.name === selected?.key);
  const view = query.get('view');

  const term = find.trim().toLocaleLowerCase();
  const matches = (entry: ProviderEntry) => filters[filter](entry)
    && (!term || [nameOf(entry.key), entry.implementation, t(`admin.providers.states.${entry.state}`)].join(' ').toLocaleLowerCase().includes(term));
  const shown = entries.filter(matches);
  const state = (entry: ProviderEntry) => <Status tone={stateTone[entry.state]}>{t(entry.state === 'warning' ? 'admin.providers.states.protectionOff' : `admin.providers.states.${entry.state}`)}</Status>;

  const scanningOff = overview.data ? !overview.data.scanningEnabled : false;
  const waiting = entries.filter((entry) => entry.state === 'restartRequired');
  const tested = (key: ProviderKey) => (outcome: string, unsaved = false) => setTests((current) => ({ ...current, [key]: { outcome, at: new Date(), unsaved } }));
  const views = selected?.key === 'storage' ? (['configuration', 'migration'] as const) : selected?.key === 'search' && group ? (['configuration', 'index'] as const) : null;
  const shownView = views?.find((name) => name === view) ?? views?.[0];

  return (
    <section aria-labelledby="admin-providers-title">
      <PageHead id="admin-providers-title" title={t('admin.tabs.providers')} subtitle={t('admin.providers.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {scanningOff && (
        <Banner tone="warn" title={t('admin.providers.scanningOffTitle')} action={selected?.key !== 'scanning' && entries.some((entry) => entry.key === 'scanning') && (
          <Link to={adminUrl('providers', { provider: 'scanning' })} className="btn btn-sm">{t('admin.providers.reviewScanning')}<NavIcon name="arrow-right" size={16} /></Link>
        )}>{t('admin.providers.scanningOffText')}</Banner>
      )}
      {waiting.length > 0 && <Banner tone="info">{t('admin.restartPending', { groups: waiting.map((entry) => nameOf(entry.key)).join(', ') })}</Banner>}
      {!data ? (error === null && <Loading />) : (
        <>
          <div className="cx-adm-chips" role="group" aria-label={t('admin.providers.filterLabel')}>
            {(Object.keys(filters) as Filter[]).map((name) => (
              <button key={name} type="button" aria-pressed={filter === name} onClick={() => setFilter(name)}>
                {filterTone[name] && <span className={`cx-adm-dot is-${filterTone[name]}`} aria-hidden="true" />}
                {t(`admin.providers.filters.${name}`)} <strong>{entries.filter(filters[name]).length}</strong>
              </button>
            ))}
          </div>
          <div className={`cx-adm-split${selected && requested === selected.key ? ' is-detail' : ''}`}>
            <nav className="cx-adm-explorer" aria-label={t('admin.providers.listLabel')}>
              <div className="cx-adm-explorer-top">
                <p>{t('admin.providers.listTitle')} <span className="cx-adm-count">{entries.length}</span></p>
                <SearchBox label={t('admin.providers.find')} value={find} onChange={setFind} />
              </div>
              {shown.length === 0 && (
                <div className="cx-adm-explorer-none">
                  <p className="cx-muted" role="status">{t('admin.none')}</p>
                  <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setFind(''); setFilter('all'); }}>{t('search.clearFilters')}</button>
                </div>
              )}
              {providerCategories.map((category) => {
                const items = category.providers.map((key) => shown.find((entry) => entry.key === key)).filter((entry): entry is ProviderEntry => !!entry);
                if (items.length === 0) return null;
                // What a search or filter found is never hidden in a closed group.
                const open = !closed.includes(category.key) || term !== '' || filter !== 'all';
                return (
                  <div key={category.key} className="cx-adm-group">
                    <button type="button" className="cx-adm-group-label" aria-expanded={open}
                      onClick={() => setClosed((all) => (all.includes(category.key) ? all.filter((key) => key !== category.key) : [...all, category.key]))}>
                      {t(`admin.providers.categories.${category.key}`)}
                      <NavIcon name={open ? 'chevron-down' : 'chevron-right'} size={14} />
                    </button>
                    {open && items.map((entry) => (
                      <ExplorerLink key={entry.key} to={adminUrl('providers', { provider: entry.key })} icon={providerIcons[entry.key]} tone={stateTone[entry.state]}
                        name={nameOf(entry.key)} text={entry.off ? t('admin.off') : entry.implementation ?? t('admin.providers.none')} status={state(entry)} current={entry === selected} />
                    ))}
                  </div>
                );
              })}
            </nav>
            {selected ? (
              <section className="cx-adm-detail" aria-labelledby="provider-title">
                <DetailHead id="provider-title" icon={providerIcons[selected.key]} title={nameOf(selected.key)} status={state(selected)}
                  text={selected.key === 'database' ? t('admin.providers.databaseText') : t(`admin.providers.texts.${selected.key}`)}
                  back={{ to: adminUrl('providers'), label: t('admin.providers.all') }} />
                {views && (
                  <TabLinks label={nameOf(selected.key)} items={views.map((name, index) => ({
                    to: adminUrl('providers', { provider: selected.key, view: index === 0 ? null : name }), label: t(`admin.providers.views.${name}`), current: name === shownView,
                  }))} />
                )}
                {selected.key === 'database' ? <DatabasePanel provider={selected.implementation ?? ''} />
                  : shownView === 'migration' ? <div className="cx-adm-detail-body"><StorageMigration canManage={canManage} activeProvider={overview.data?.storageProvider ?? 'Local'} /></div>
                    : shownView === 'index' || !group ? <SearchIndex canManage={canManage} />
                      : group.name === 'ai' ? <AiTranslationProviders canManage={canManage} onTested={tested('ai')} onChanged={() => { setTests(({ ai: _, ...rest }) => rest); profiles.reload(); }} />
                        : (
                          <ProviderForm key={group.name} group={group} canManage={canManage} lastTest={tests[group.name] ?? null} onTested={tested(group.name)}
                            onSaved={(updated) => {
                              setData((list) => list && list.map((g) => (g.name === updated.name ? updated : g)));
                              // The earlier test was of the values before.
                              setTests(({ [updated.name]: _, ...rest }) => rest);
                            }} />
                        )}
              </section>
            ) : <EmptyState icon="layers" title={t('admin.none')} />}
          </div>
        </>
      )}
      <Footnote>{t('admin.providers.stateNote')}</Footnote>
    </section>
  );
}
