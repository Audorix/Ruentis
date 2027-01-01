import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation } from '../../app/router';
import { ApiError } from '../../shared/api/httpClient';
import { ConfirmDialog } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { formatBytes } from '../attachments/Attachments';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { adminUrl } from './adminRoute';
import { PhoneNotificationsNote } from './PhoneNotificationsNote';
import { groupIcons, humanDuration, removesData, sameValue, sectionsOf, settingGroups, unitOf, zeroMeaning, type SettingGroup } from './settings';
import { ActionBar, DetailHead, EmptyState, ExplorerLink, Footnote, IconTile, Loading, PageHead, SearchBox, SourceTag, useLoad, useUnsavedGuard } from './ui';

/**
 * The live settings: categories on the left, the fields of one on the right. Changes are collected
 * across the categories and saved together; those after which data is removed are shown once more first.
 */
export function SettingsPage({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation();
  const { query } = useLocation();
  const { data, setData, error, setError } = useLoad(api.getSettings, []);
  const [find, setFind] = useState('');
  const [draft, setDraft] = useState<Record<string, unknown>>({});
  const [review, setReview] = useState<Record<string, unknown> | null>(null);
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const [showSources, setShowSources] = useState(true);
  const [details, setDetails] = useState<readonly string[]>([]);
  const changes = Object.keys(draft).length;
  // Moving between the categories keeps the changes.
  const guard = useUnsavedGuard(changes > 0, (next) => next.get('tab') === 'settings');

  const save = async (values: Record<string, unknown>) => {
    setReview(null);
    setBusy(true);
    setError(null);
    setDetails([]);
    setSaved(false);
    try {
      setData(await api.saveSettings(values));
      setDraft((all) => Object.fromEntries(Object.entries(all).filter(([key]) => !(key in values))));
      setSaved(true);
    } catch (err) {
      setError(err);
      if (err instanceof ApiError) setDetails(err.details);
    } finally {
      setBusy(false);
    }
  };
  const settingOf = (key: string) => data?.find((s) => s.key === key);
  const request = (values: Record<string, unknown>) => {
    if (Object.keys(values).some((key) => { const setting = settingOf(key); return setting && removesData(setting); })) setReview(values);
    else void save(values);
  };

  const label = (s: api.RuntimeSetting) => t(`admin.settings.keys.${s.key.replace(/:/g, '_')}`);
  const inWords = (setting: api.RuntimeSetting, value: unknown) => {
    if (value === null) return t('admin.settings.itsDefault');
    const zero = Number(value) === 0 ? zeroMeaning(setting) : null;
    const days = t('admin.duration.days', { count: Number(value) });
    return zero ? `${days} (${t(zero)})` : days;
  };
  const term = find.trim().toLocaleLowerCase();
  const available = settingGroups.filter((g) => data?.some((s) => s.group === g));
  const requested = available.find((g) => g === query.get('group'));
  const current = requested ?? available[0] ?? 'access';
  const matches = (s: api.RuntimeSetting) => [label(s), t(`admin.settings.groups.${s.group}`)].join(' ').toLocaleLowerCase().includes(term);
  const found = term ? (data ?? []).filter(matches) : [];
  const changedIn = (g: SettingGroup) => Object.keys(draft).filter((key) => settingOf(key)?.group === g).length;

  const field = (setting: api.RuntimeSetting) => (
    <SettingRow
      key={setting.key}
      setting={setting}
      value={setting.key in draft ? draft[setting.key] : setting.value}
      disabled={!canManage || setting.locked}
      showSource={showSources}
      changed={setting.key in draft}
      fieldErrors={error instanceof ApiError ? error.fieldErrors[setting.key] ?? [] : []}
      onChange={(value) => {
        setSaved(false);
        setDraft(({ [setting.key]: _, ...rest }) => (sameValue(value, setting.value) ? rest : { ...rest, [setting.key]: value }));
      }}
      onReset={canManage && setting.source === 'database' ? () => request({ [setting.key]: null }) : undefined}
    />
  );
  const sections = (settings: readonly api.RuntimeSetting[], group: SettingGroup) => sectionsOf(settings, group).map((section) => (
    <fieldset key={section.key} className="cx-adm-fieldset">
      <legend>
        <IconTile icon={section.icon} tone="neutral" />
        <span>
          <strong>{t(`admin.settings.sections.${section.key}.title`)}</strong>
          <small>{t(`admin.settings.sections.${section.key}.text`)}</small>
        </span>
      </legend>
      <div className="cx-adm-fields">{section.items.map(field)}</div>
    </fieldset>
  ));

  return (
    <section aria-labelledby="admin-settings-title">
      {guard.dialog}
      {review && (
        <ConfirmDialog title={t('admin.settings.review.title')} text={t('admin.settings.review.text')} keepLabel={t('confirm.cancel')} confirmLabel={t('admin.save')}
          busyLabel={t('auth.working')} closeLabel={t('confirm.close')} onKeep={() => setReview(null)} onConfirm={() => void save(review)}>
          <ul className="cx-adm-review">
            {Object.entries(review).map(([key, value]) => {
              const setting = settingOf(key);
              return setting && removesData(setting) && (
                <li key={key}><strong>{label(setting)}</strong><span>{inWords(setting, setting.value)} → {inWords(setting, value)}</span></li>
              );
            })}
          </ul>
        </ConfirmDialog>
      )}
      <PageHead id="admin-settings-title" title={t('admin.tabs.settings')} subtitle={t('admin.settings.intro')} actions={(
        <button type="button" className="btn btn-outline-secondary" aria-pressed={showSources} onClick={() => setShowSources((v) => !v)}>
          {t(showSources ? 'admin.settings.hideSources' : 'admin.settings.viewSources')}
        </button>
      )} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {details.length > 0 && <ul className="text-danger small">{details.map((d) => <li key={d}>{d}</li>)}</ul>}
      {!data ? (error === null && <Loading />) : (
        <div className={`cx-adm-split${requested || term ? ' is-detail' : ''}${term ? ' is-search' : ''}`}>
          <nav className="cx-adm-explorer" aria-label={t('admin.settings.groupsLabel')}>
            <div className="cx-adm-explorer-top"><SearchBox label={t('admin.settings.find')} value={find} onChange={setFind} /></div>
            <div className="cx-adm-group" onClick={() => setFind('')}>
              {available.map((g) => (
                <ExplorerLink key={g} to={adminUrl('settings', { group: g })} icon={groupIcons[g]} name={t(`admin.settings.groups.${g}`)} current={g === current && !term}
                  text={term ? t('admin.settings.matches', { count: found.filter((s) => s.group === g).length }) : t(`admin.settings.groupText.${g}`)}
                  trail={changedIn(g) > 0 ? <span className="cx-adm-changes" title={t('admin.settings.unsaved', { count: changedIn(g) })}>{changedIn(g)}<span className="visually-hidden"> {t('admin.unsaved.edited')}</span></span> : undefined} />
              ))}
            </div>
          </nav>
          <section className="cx-adm-detail" aria-labelledby="settings-group-title">
            {term ? (
              <>
                <div className="cx-adm-detail-head"><IconTile icon="search" large /><div><h2 id="settings-group-title">{t('admin.settings.results')}</h2><p role="status">{t('admin.settings.matches', { count: found.length })}</p></div></div>
                <div className="cx-adm-detail-body">
                  {found.length === 0 && <EmptyState icon="search" title={t('admin.none')} action={<button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setFind('')}>{t('search.clearFilters')}</button>} />}
                  {available.filter((g) => found.some((s) => s.group === g)).map((g) => (
                    <section key={g} aria-label={t(`admin.settings.groups.${g}`)}>
                      <h3 className="cx-adm-subheading">{t(`admin.settings.groups.${g}`)}</h3>
                      {sections(found, g)}
                    </section>
                  ))}
                </div>
              </>
            ) : (
              <>
                <DetailHead id="settings-group-title" icon={groupIcons[current]} title={t(`admin.settings.groups.${current}`)} text={t(`admin.settings.groupText.${current}`)}
                  back={{ to: adminUrl('settings'), label: t('admin.settings.all') }} />
                <div className="cx-adm-detail-body">{sections(data, current)}</div>
              </>
            )}
            {canManage && (
              <ActionBar changed={changes > 0} message={saved && changes === 0 ? t('admin.settings.saved') : changes > 0 ? t('admin.settings.unsaved', { count: changes }) : t('admin.settings.noChanges')}>
                <button type="button" className="btn btn-outline-secondary" disabled={busy || changes === 0} onClick={() => { setDraft({}); setError(null); setDetails([]); }}>{t('admin.discard')}</button>
                <button type="button" className="btn btn-primary" disabled={busy || changes === 0} onClick={() => request(draft)}>{t('admin.save')}</button>
              </ActionBar>
            )}
          </section>
        </div>
      )}
      <Footnote icon="lock">{t('admin.settings.lockedNote')}</Footnote>
    </section>
  );
}

function SettingRow({
  setting,
  value,
  disabled,
  showSource,
  changed,
  fieldErrors,
  onChange,
  onReset,
}: {
  setting: api.RuntimeSetting;
  value: unknown;
  disabled: boolean;
  showSource: boolean;
  changed: boolean;
  fieldErrors: readonly string[];
  onChange: (value: unknown) => void;
  onReset: (() => void) | undefined;
}) {
  const { t, i18n } = useTranslation();
  const id = `setting-${setting.key.replace(/:/g, '-')}`;
  const label = t(`admin.settings.keys.${setting.key.replace(/:/g, '_')}`);
  const numeric = typeof value === 'number' ? value : Number(value ?? 0);
  const zero = zeroMeaning(setting);
  const extra = setting.kind === 'date'
    ? (value ? null : t('admin.settings.dateOff'))
    : setting.kind === 'duration'
    ? humanDuration(numeric, t)
    : setting.kind === 'bytes' && numeric === 0 && setting.min === 0
      ? t('admin.settings.zeroUnlimited')
      : setting.kind === 'bytes' ? formatBytes(numeric, i18n.language)
        : zero ? t(zero) : null;

  let control: ReactNode;
  switch (setting.kind) {
    case 'boolean':
      control = (
        <div className="form-check form-switch">
          <input id={id} className="form-check-input" type="checkbox" role="switch" checked={Boolean(value)} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
          <label className="form-check-label" htmlFor={id}>{label}</label>
        </div>
      );
      break;
    case 'choice':
      control = (
        <select id={id} className="form-select" value={String(value ?? '')} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
          {setting.choices?.map((c) => <option key={c} value={c}>{t(`admin.choices.${c}`, { defaultValue: c })}</option>)}
        </select>
      );
      break;
    case 'date':
      control = <input id={id} className="form-control" type="date" value={String(value ?? '')} disabled={disabled} onChange={(e) => onChange(e.target.value)} />;
      break;
    case 'languages':
    case 'extensions': {
      const list = Array.isArray(value) ? (value as string[]) : [];
      const checks = (
        <div className="cx-adm-options" role="group" aria-labelledby={`${id}-label`}>
          {setting.choices?.map((c) => (
            <label key={c} className="form-check form-check-inline">
              <input className="form-check-input" type="checkbox" checked={list.includes(c)} disabled={disabled}
                onChange={(e) => onChange(e.target.checked ? [...list, c] : list.filter((x) => x !== c))} />
              <span className="form-check-label">{setting.kind === 'languages' ? t(`language.${c}`) : c}</span>
            </label>
          ))}
        </div>
      );
      control = setting.kind === 'extensions' ? (
        <details className="cx-adm-extensions">
          <summary>
            <NavIcon name="chevron-down" size={18} />
            <span id={`${id}-label`}>{label}</span>
            <span className="cx-muted ms-auto">{t('admin.settings.extensionsCount', { count: list.length })}</span>
          </summary>
          {checks}
        </details>
      ) : checks;
      break;
    }
    default: {
      const unit = setting.kind === 'bytes' ? 1024 * 1024 : 1;
      const suffix = unitOf(setting, t);
      control = (
        <div className="input-group">
          <input
            id={id}
            className="form-control"
            type="number"
            min={setting.min !== null ? Math.ceil(setting.min / unit) : undefined}
            max={setting.max !== null ? Math.floor(setting.max / unit) : undefined}
            step={setting.kind === 'bytes' ? 'any' : 1}
            value={setting.kind === 'bytes' ? Math.round((numeric / unit) * 100) / 100 : numeric}
            disabled={disabled}
            onChange={(e) => onChange(Math.round(Number(e.target.value) * unit))}
          />
          {suffix && <span className="input-group-text">{suffix}</span>}
        </div>
      );
    }
  }

  const wide = setting.key === 'Notifications:Phones' || setting.kind === 'extensions' || setting.kind === 'languages' || setting.kind === 'boolean';
  return (
    <div className={`cx-adm-field${wide ? ' is-wide' : ''}${changed ? ' is-changed' : ''}`}>
      {setting.kind !== 'boolean' && setting.kind !== 'extensions' && (
        <label id={`${id}-label`} htmlFor={id} className="form-label">{label}</label>
      )}
      {control}
      <div className="cx-adm-field-meta">
        {/* A lock always shows: without it a switch that does nothing has no explanation. */}
        {(showSource || setting.locked) && <SourceTag source={setting.source} locked={setting.locked} />}
        {extra && <span>{extra}</span>}
        {changed && <span className="cx-adm-edited">{t('admin.unsaved.edited')}</span>}
        {onReset && <button type="button" className="btn btn-link btn-sm p-0" onClick={onReset}>{t('admin.reset')}</button>}
      </div>
      {setting.key === 'Notifications:Phones' && <PhoneNotificationsNote choice={String(value)} saved={String(setting.value)} />}
      {fieldErrors.map((code) => (
        <div key={code} className="invalid-feedback d-block">{t(`admin.errors.${code}`, { defaultValue: t('fieldErrors.invalid') })}</div>
      ))}
    </div>
  );
}
