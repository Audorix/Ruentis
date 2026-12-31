import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../../../shared/api/httpClient';
import { FormAlert } from '../../../shared/components/Field';
import { NavIcon } from '../../../shared/components/NavIcon';
import { useAuth } from '../../auth/AuthContext';
import { errorMessage } from '../../auth/errors';
import * as api from '../adminApi';
import { ActionBar, IconTile, SourceTag, useUnsavedGuard } from '../ui';
import { inconclusive, succeeded, type ProviderTest } from './providerState';

/** "Email:Smtp:Host" → "Smtp"; two-part keys belong to the general part of the form. */
const fieldSection = (key: string) => (key.split(':').length > 2 ? key.split(':')[1]! : '');

/** The fields of one provider group, a test of them, saved or not, and the bar to save. Secrets are never shown. */
export function ProviderForm({ group, canManage, lastTest, onTested, onSaved }: {
  group: api.ProviderGroup;
  canManage: boolean;
  lastTest: ProviderTest | null;
  onTested: (outcome: string, unsaved: boolean) => void;
  onSaved: (group: api.ProviderGroup) => void;
}) {
  const { t, i18n } = useTranslation();
  const { user } = useAuth();
  const [draft, setDraft] = useState<Record<string, unknown>>({});
  const [error, setError] = useState<unknown>(null);
  const [details, setDetails] = useState<readonly string[]>([]);
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const changes = Object.keys(draft).length;
  const guard = useUnsavedGuard(changes > 0);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    setDetails([]);
    setSaved(false);
    try {
      await action();
    } catch (err) {
      setError(err);
      if (err instanceof ApiError) setDetails(err.details);
    } finally {
      setBusy(false);
    }
  };

  const providerField = group.fields.find((f) => f.key.endsWith(':Provider'));
  const chosen = String((providerField && (providerField.key in draft ? draft[providerField.key] : providerField.value)) ?? '').toLowerCase();
  // Only the fields of the chosen provider (Email:Smtp:* for SMTP), plus the shared ones.
  const visible = ['ai', 'speech', 'assistants', 'embeddings'].includes(group.name) ? group.fields : group.fields.filter((f) => !fieldSection(f.key) || fieldSection(f.key).toLowerCase() === chosen);
  const sections = [...new Set(visible.map((f) => fieldSection(f.key)))];
  const testable = group.name !== 'captcha';

  const fieldControl = (field: api.ProviderField) => {
    const id = `provider-${field.key.replace(/:/g, '-')}`;
    const disabled = !canManage || field.locked;
    const current = field.key in draft ? draft[field.key] : field.value;
    const label = t(`admin.providers.keys.${field.key.replace(/:/g, '_')}`);
    const set = (value: unknown) => {
      setSaved(false);
      setDraft((all) => {
        const { [field.key]: _, ...rest } = all;
        // Back to the saved value is no change. A typed secret always is one: the saved one is unknown here.
        return field.kind === 'secret' ? (value === '' ? rest : { ...all, [field.key]: value }) : value === field.value ? rest : { ...all, [field.key]: value };
      });
    };
    return (
      <div key={field.key} className={`cx-adm-field${field.kind === 'boolean' || field.kind === 'secret' ? ' is-wide' : ''}`}>
        {field.kind === 'boolean' ? (
          <div className="form-check form-switch">
            <input id={id} className="form-check-input" type="checkbox" role="switch" checked={Boolean(current)} disabled={disabled} onChange={(e) => set(e.target.checked)} />
            <label className="form-check-label" htmlFor={id}>{label}</label>
          </div>
        ) : (
          <>
            <label htmlFor={id} className="form-label">{label}</label>
            {field.kind === 'choice' ? (
              <select id={id} className="form-select" value={String(current ?? '')} disabled={disabled} onChange={(e) => set(e.target.value)}>
                {!field.hasValue && !(field.key in draft) && <option value="">—</option>}
                {field.choices?.map((c) => <option key={c} value={c}>{c}</option>)}
              </select>
            ) : (
              <div className={field.kind === 'secret' ? 'cx-secret-field' : undefined}>
                {field.kind === 'secret' && <NavIcon name="lock" size={18} />}
                <input
                  id={id}
                  className="form-control"
                  type={field.kind === 'secret' ? 'password' : field.kind === 'integer' ? 'number' : 'text'}
                  autoComplete={field.kind === 'secret' ? 'new-password' : 'off'}
                  placeholder={field.kind === 'secret' ? t(field.hasValue ? 'admin.providers.secretSet' : 'admin.providers.secretEmpty') : undefined}
                  value={field.kind === 'secret' ? String(draft[field.key] ?? '') : String(current ?? '')}
                  disabled={disabled}
                  onChange={(e) => set(field.kind === 'integer' ? (e.target.value === '' ? null : Number(e.target.value)) : e.target.value)}
                />
              </div>
            )}
          </>
        )}
        <div className="cx-adm-field-meta">
          <SourceTag source={field.source} locked={field.locked} />
          {field.key in draft && <span className="cx-adm-edited">{t('admin.unsaved.edited')}</span>}
        </div>
      </div>
    );
  };

  const tone = !lastTest || inconclusive(lastTest.outcome) ? 'neutral' : succeeded(lastTest.outcome) ? 'good' : 'bad';
  return (
    <form
      className="cx-adm-detail-form"
      onSubmit={(e) => {
        e.preventDefault();
        if (changes === 0) return;
        void run(async () => {
          onSaved(await api.saveProvider(group.name, draft));
          setDraft({});
          setSaved(true);
        });
      }}
    >
      {guard.dialog}
      <div className="cx-adm-detail-body">
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {details.length > 0 && (
          <ul className="text-danger small">
            {details.map((d) => <li key={d}>{d}</li>)}
          </ul>
        )}
        {saved && <FormAlert tone="success">{t('admin.providers.outcomes.saved')}</FormAlert>}
        {sections.map((section) => (
          <section key={section || 'general'} className="cx-adm-section">
            <h3>{section ? t(`admin.providers.sections.${section}`, { defaultValue: section }) : t('admin.providers.views.configuration')}</h3>
            <div className="cx-adm-fields">{visible.filter((f) => fieldSection(f.key) === section).map(fieldControl)}</div>
          </section>
        ))}
        {testable && (
          <section className="cx-adm-section" aria-labelledby={`provider-test-${group.name}`}>
            <h3 id={`provider-test-${group.name}`}>{t(group.name === 'email' ? 'admin.providers.testEmailTitle' : 'admin.providers.testTitle')}</h3>
            <p className="cx-muted">{t(group.name === 'email' ? 'admin.providers.testEmailHint' : 'admin.providers.testHint')}</p>
            {group.name === 'email' && (
              <div className="cx-adm-field mb-3">
                <label className="form-label" htmlFor="provider-test-recipient">{t('admin.providers.recipient')}</label>
                <input id="provider-test-recipient" className="form-control" value={user?.email ?? ''} readOnly disabled />
                <p className="form-text">{t('admin.providers.recipientHint')}</p>
              </div>
            )}
            <div className="cx-adm-tile" aria-live="polite">
              <IconTile icon={tone === 'good' ? 'check' : tone === 'bad' ? 'alert' : 'clock'} tone={tone} />
              <div>
                <strong>{lastTest ? t(`admin.providers.outcomes.${lastTest.outcome}`) : t('admin.providers.notTested')}</strong>
                <p>
                  {t('admin.providers.lastTest')} {lastTest ? lastTest.at.toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' }) : '—'}
                  {lastTest?.unsaved && ` · ${t('admin.providers.testedUnsaved')}`}
                </p>
              </div>
              {canManage && (
                <button type="button" className="btn btn-outline-secondary" disabled={busy}
                  onClick={() => void run(async () => onTested((await api.testProvider(group.name, draft)).outcome, changes > 0))}>
                  {t(group.name === 'email' ? 'admin.providers.sendTest' : 'admin.providers.test')}
                </button>
              )}
            </div>
            {group.name === 'email' && <p className="cx-adm-note"><strong>{t('admin.providers.deliveryTitle')}</strong> {t('admin.providers.deliveryText')}</p>}
          </section>
        )}
        <p className="cx-adm-note">{t('admin.providers.intro')}</p>
      </div>
      {canManage && (
        <ActionBar changed={changes > 0} message={changes > 0 ? t('admin.settings.unsaved', { count: changes }) : t('admin.settings.noChanges')}>
          <button type="button" className="btn btn-outline-secondary" disabled={busy || changes === 0} onClick={() => { setDraft({}); setError(null); setDetails([]); }}>{t('admin.discard')}</button>
          <button type="submit" className="btn btn-primary" disabled={busy || changes === 0}>{t('admin.providers.saveConfiguration')}</button>
        </ActionBar>
      )}
    </form>
  );
}
