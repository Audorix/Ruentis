import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../../../shared/api/httpClient';
import { useConfirm } from '../../../shared/components/ConfirmDialog';
import { FormAlert } from '../../../shared/components/Field';
import { errorMessage } from '../../auth/errors';
import * as api from '../adminApi';
import { ActionBar, Loading, useUnsavedGuard } from '../ui';

/** The AI providers that can translate messages: several saved profiles, one of them in use. Changes apply at once. */
export function AiTranslationProviders({ canManage, onTested, onChanged }: { canManage: boolean; onTested: (outcome: string) => void; onChanged: () => void }) {
  const { t } = useTranslation();
  const [profiles, setProfiles] = useState<api.AiTranslationProviderProfile[] | null>(null);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [provider, setProvider] = useState<api.AiTranslationProviderProfileRequest['provider']>('OpenAICompatible');
  const [endpoint, setEndpoint] = useState('');
  const [model, setModel] = useState('');
  const [apiKey, setApiKey] = useState('');
  const [maxOutputTokens, setMaxOutputTokens] = useState(4000);
  const [timeoutSeconds, setTimeoutSeconds] = useState(45);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [details, setDetails] = useState<readonly string[]>([]);
  const [outcome, setOutcome] = useState<string | null>(null);
  const [changed, setChanged] = useState(false);
  const [confirm, confirmDialog] = useConfirm();
  const guard = useUnsavedGuard(changed);

  const refresh = useCallback(async () => setProfiles(await api.getAiTranslationProviders()), []);
  useEffect(() => { void refresh().catch(setError); }, [refresh]);

  const reset = () => {
    setChanged(false);
    setSelectedId(null);
    setEditingId(null); setName(''); setProvider('OpenAICompatible'); setEndpoint(''); setModel('');
    setApiKey(''); setMaxOutputTokens(4000); setTimeoutSeconds(45); setError(null); setDetails([]); setOutcome(null);
  };
  const edit = (item: api.AiTranslationProviderProfile) => {
    setChanged(false);
    setSelectedId(item.id);
    setEditingId(item.legacy ? null : item.id); setName(item.legacy ? '' : item.name);
    setProvider(item.provider === 'Ollama' || item.provider === 'Anthropic' ? item.provider : 'OpenAICompatible'); setEndpoint(item.endpoint); setModel(item.model);
    setApiKey(''); setMaxOutputTokens(item.maxOutputTokens); setTimeoutSeconds(item.timeoutSeconds); setError(null); setDetails([]); setOutcome(null);
  };
  const save = async (event: FormEvent) => {
    event.preventDefault(); setBusy(true); setError(null); setDetails([]); setOutcome(null);
    try {
      const request: api.AiTranslationProviderProfileRequest = { name, provider, endpoint, model, apiKey, maxOutputTokens, timeoutSeconds };
      const saved = editingId ? await api.updateAiTranslationProvider(editingId, request) : await api.createAiTranslationProvider(request);
      await refresh(); edit(saved); setOutcome('saved'); onChanged();
    } catch (cause) { setError(cause); if (cause instanceof ApiError) setDetails(cause.details); }
    finally { setBusy(false); }
  };
  const test = async () => {
    const profileId = editingId ?? (selected?.legacy ? 'legacy' : null);
    if (!profileId) return;
    setBusy(true); setError(null); setDetails([]); setOutcome(null);
    try {
      const result = (await api.testAiTranslationProvider(profileId)).outcome;
      setOutcome(result);
      // The state of the service is that of the profile in use, as saved.
      if (selected?.active && !changed) onTested(result);
    }
    catch (cause) { setError(cause); if (cause instanceof ApiError) setDetails(cause.details); }
    finally { setBusy(false); }
  };
  const activate = async (id: string) => {
    setBusy(true); setError(null); setDetails([]);
    try { await api.activateAiTranslationProvider(id); await refresh(); onChanged(); }
    catch (cause) { setError(cause); if (cause instanceof ApiError) setDetails(cause.details); }
    finally { setBusy(false); }
  };
  const remove = async (item: api.AiTranslationProviderProfile) => {
    const ok = await confirm({ title: t('admin.aiTranslation.deleteTitle'), text: t('admin.aiTranslation.deleteText', { name: item.name }), confirmLabel: t('admin.aiTranslation.deleteAction') });
    if (!ok) return;
    setBusy(true); setError(null); setDetails([]);
    try { await api.deleteAiTranslationProvider(item.id); await refresh(); if (editingId === item.id) reset(); }
    catch (cause) { setError(cause); if (cause instanceof ApiError) setDetails(cause.details); }
    finally { setBusy(false); }
  };

  const selected = profiles?.find(item => item.id === selectedId);
  const choose = (next: () => void) => void guard.leave().then((ok) => { if (ok) next(); });
  return (
    <form className="cx-adm-detail-form" onSubmit={save}>
      {confirmDialog}
      {guard.dialog}
      <div className="cx-adm-detail-body">
        <section className="cx-adm-section" aria-labelledby="ai-translation-providers-title">
          <div className="cx-adm-section-title">
            <div>
              <h3 id="ai-translation-providers-title">{t('admin.aiTranslation.title')}</h3>
              <p>{t('admin.aiTranslation.hint')}</p>
            </div>
            {canManage && <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => choose(reset)}>{t('admin.aiTranslation.add')}</button>}
          </div>
          {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
          {details.length > 0 && <ul className="text-danger small">{details.map(detail => <li key={detail}>{detail}</li>)}</ul>}
          {profiles === null ? <Loading /> : profiles.length === 0 ? <p className="cx-muted mb-0">{t('admin.aiTranslation.empty')}</p> : (
            <ul className="list-unstyled cx-ai-provider-list">
              {profiles.map(item => (
                <li key={item.id} className="cx-ai-provider-item">
                  <button type="button" className="cx-ai-provider-select" onClick={() => choose(() => edit(item))} aria-current={selectedId === item.id ? 'true' : undefined}>
                    <strong>{item.name}</strong><span className="cx-muted">{item.provider} · {item.model}</span>
                  </button>
                  {item.active && <span className="cx-adm-pill is-accent">{t('admin.aiTranslation.active')}</span>}
                  {canManage && !item.active && !item.legacy && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={() => void activate(item.id)}>{t('admin.aiTranslation.makeActive')}</button>}
                  {canManage && !item.active && !item.legacy && <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => void remove(item)}>{t('admin.aiTranslation.delete')}</button>}
                </li>
              ))}
            </ul>
          )}
        </section>
        {canManage && (
          <section className="cx-adm-section" aria-labelledby="ai-translation-editor-title">
            <h3 id="ai-translation-editor-title">{editingId ? t('admin.aiTranslation.edit') : t('admin.aiTranslation.new')}</h3>
            {selected?.legacy && <p className="cx-adm-note">{t('admin.aiTranslation.legacyHint')}</p>}
          <div className="cx-adm-fields">
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.name')}</span><input className="form-control" required maxLength={80} value={name} onChange={e => { setName(e.target.value); setChanged(true); }} /></label>
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.provider')}</span><select className="form-select" value={provider} onChange={e => {
              const value = e.target.value as typeof provider;
              setProvider(value);
              setChanged(true);
              if (value === 'Anthropic') { setMaxOutputTokens(16000); setModel(current => current || 'claude-opus-5-6'); }
            }}><option value="OpenAICompatible">OpenAI compatible</option><option value="Ollama">Ollama</option><option value="Anthropic">Claude (Anthropic)</option></select></label>
            <label className="cx-adm-field is-wide"><span className="form-label">{t(provider === 'Anthropic' ? 'admin.aiTranslation.endpointOptional' : 'admin.aiTranslation.endpoint')}</span><input className="form-control" type="url" required={provider !== 'Anthropic'} value={endpoint} onChange={e => { setEndpoint(e.target.value); setChanged(true); }} placeholder="https://api.example.com/v1" /></label>
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.model')}</span><input className="form-control" required value={model} onChange={e => { setModel(e.target.value); setChanged(true); }} /></label>
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.apiKey')}</span><input className="form-control" type="password" autoComplete="new-password" value={apiKey} onChange={e => { setApiKey(e.target.value); setChanged(true); }} placeholder={selected?.hasApiKey ? t('admin.providers.secretSet') : t('admin.providers.secretEmpty')} />{selected?.hasApiKey && <small className="form-text">{t('admin.aiTranslation.keyPreserved')}</small>}</label>
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.maxOutputTokens')}</span><input className="form-control" type="number" min={64} max={16000} required value={maxOutputTokens} onChange={e => { setMaxOutputTokens(Number(e.target.value)); setChanged(true); }} />{provider === 'Anthropic' && <small className="form-text">{t('admin.aiTranslation.anthropicHint')}</small>}</label>
            <label className="cx-adm-field"><span className="form-label">{t('admin.aiTranslation.timeout')}</span><input className="form-control" type="number" min={5} max={120} required value={timeoutSeconds} onChange={e => { setTimeoutSeconds(Number(e.target.value)); setChanged(true); }} /></label>
          </div>
            {outcome && <FormAlert tone={outcome === 'saved' || outcome === 'ok' ? 'success' : 'danger'}>{t(outcome === 'saved' ? 'admin.aiTranslation.saved' : `admin.providers.outcomes.${outcome}`, { defaultValue: outcome })}</FormAlert>}
            {(editingId || selected?.legacy) && <button type="button" className="btn btn-outline-secondary mt-3" disabled={busy} onClick={() => void test()}>{t('admin.aiTranslation.test')}</button>}
          </section>
        )}
      </div>
      {canManage && (
        <ActionBar changed={changed} message={t(changed ? 'admin.unsaved.state' : 'admin.settings.noChanges')}>
          <button type="button" className="btn btn-outline-secondary" disabled={busy || !changed} onClick={() => (selected ? edit(selected) : reset())}>{t('admin.discard')}</button>
          <button type="submit" className="btn btn-primary" disabled={busy}>{t('admin.providers.saveConfiguration')}</button>
        </ActionBar>
      )}
    </form>
  );
}
