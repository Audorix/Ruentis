import { useCallback, useEffect, useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { BotResponse, ChoosableBotPlaces } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { Field, FormAlert } from '../../shared/components/Field';
import { ShownOnce } from '../../shared/components/ShownOnce';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from '../bots/botsApi';
import { BotPlaces } from './BotPlaces';

const blank: api.BotSettings = { description: '', managersMayAdd: false, directChats: false, ai: null };
const settingsOf = (bot: BotResponse): api.BotSettings => ({
  description: bot.description ?? '', managersMayAdd: bot.managersMayAdd, directChats: bot.directChats,
  ai: bot.ai ? { groups: bot.ai.groups, support: bot.ai.support, knowledge: bot.ai.knowledge, workspaceIds: bot.ai.workspaces.map((p) => p.id), channelIds: bot.ai.channels.map((p) => p.id) } : null,
});

/** Phase 170: accounts for programs. Creating one here is the administrator's approval. */
export function OrganizationBotsSection({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [bots, setBots] = useState<BotResponse[] | null>(null);
  const [name, setName] = useState('');
  const [settings, setSettings] = useState(blank);
  const [editing, setEditing] = useState<{ id: string; settings: api.BotSettings } | null>(null);
  const [shown, setShown] = useState<{ name: string; key: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const [places, setPlaces] = useState<ChoosableBotPlaces | null>(null);

  const load = useCallback(() => api.listBots(organizationId).then(setBots), [organizationId]);
  useEffect(() => {
    load().catch(setError);
    api.listBotPlaces(organizationId).then(setPlaces).catch(setError);
  }, [load, organizationId]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
    // Also after an error: another administrator may have changed the list.
    await load().catch(() => undefined);
  };

  const create = (event: FormEvent) => {
    event.preventDefault();
    const chosen = name.trim();
    void run(async () => {
      setShown({ name: chosen, key: await api.createBot(organizationId, { name: chosen, ...settings }) });
      setName('');
      setSettings(blank);
    });
  };
  const save = (event: FormEvent, bot: BotResponse) => {
    event.preventDefault();
    void run(async () => {
      await api.changeBot(organizationId, bot.id, { ...editing!.settings, paused: bot.paused });
      setEditing(null);
    });
  };
  const setPaused = (bot: BotResponse) =>
    void run(() => api.changeBot(organizationId, bot.id, { ...settingsOf(bot), paused: !bot.paused }));
  const renew = async (bot: BotResponse) => {
    if (!(await confirm({ title: t('bots.newKeyTitle', { name: bot.name }), text: t('bots.newKeyText'), confirmLabel: t('bots.newKey') }))) return;
    await run(async () => setShown({ name: bot.name, key: await api.replaceBotKey(organizationId, bot.id) }));
  };
  const withdraw = async (bot: BotResponse) => {
    if (!(await confirm({ title: t('bots.withdrawTitle', { name: bot.name }), text: t('bots.withdrawText'), confirmLabel: t('bots.withdraw') }))) return;
    await run(async () => {
      await api.withdrawBot(organizationId, bot.id);
      setShown(null);
      setEditing(null);
    });
  };

  const whereText = ({ ai }: BotResponse) => {
    const where = [
      ...ai!.workspaces.map((p) => p.name ?? t('bots.hiddenWorkspace')),
      ...ai!.channels.map((p) => (p.name ? `#${p.name}` : t('integrations.accounts.hiddenChannel'))),
      ...(ai!.groups ? [t('bots.groups')] : []),
      ...(ai!.support ? [t('bots.support')] : []),
    ];
    return where.length > 0 ? t('bots.worksIn', { places: where.join(', ') }) : t('bots.worksNowhere');
  };

  return (
    <section className="cx-card" aria-labelledby="org-bots-title">
      {dialog}
      <h2 id="org-bots-title" className="cx-card-title">{t('bots.title')}</h2>
      <p className="cx-muted">{t('bots.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {shown && <ShownOnce key={shown.key} text={t('bots.keyOnce', { name: shown.name })} value={shown.key} onDone={() => setShown(null)} />}
      {bots?.length === 0 && <p>{t('bots.none')}</p>}
      {bots && bots.length > 0 && (
        <ul className="list-unstyled">
          {bots.map((bot) => (
            <li key={bot.id} className="cx-deleted-item">
              <div className="d-flex flex-wrap align-items-center gap-2">
                <div className="flex-grow-1 text-break">
                  <strong>{bot.name}</strong> {bot.ai && <span className="cx-tag cx-bot-tag">{t('conversations.ai')}</span>} {bot.paused && <span className="cx-tag">{t('bots.paused')}</span>}
                  {bot.description && <div>{bot.description}</div>}
                  {bot.ai && <div>{whereText(bot)}{bot.ai.knowledge && <> {t('bots.readsKnowledge')}</>}</div>}
                  <div className="cx-muted small">
                    {t('bots.keyEnding', { ending: bot.keyEnding })} · {t('bots.rooms', { count: bot.rooms })} · {bot.lastUsedAtUtc ? t('bots.lastUsed', { date: formatDateTime(bot.lastUsedAtUtc, i18n.language) }) : t('bots.neverUsed')}
                  </div>
                </div>
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-expanded={editing?.id === bot.id} aria-label={t('bots.changeNamed', { name: bot.name })}
                  onClick={() => setEditing(editing?.id === bot.id ? null : { id: bot.id, settings: settingsOf(bot) })}>
                  {t('bots.change')}
                </button>
                <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} aria-label={t(bot.paused ? 'bots.resumeNamed' : 'bots.pauseNamed', { name: bot.name })} onClick={() => setPaused(bot)}>
                  {t(bot.paused ? 'bots.resume' : 'bots.pause')}
                </button>
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('bots.newKeyNamed', { name: bot.name })} onClick={() => void renew(bot)}>{t('bots.newKey')}</button>
                <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('bots.withdrawNamed', { name: bot.name })} onClick={() => void withdraw(bot)}>{t('bots.withdraw')}</button>
              </div>
              {editing?.id === bot.id && (
                <form className="cx-subpanel mt-2" aria-label={t('bots.changeNamed', { name: bot.name })} onSubmit={(event) => save(event, bot)}>
                  <Settings value={editing.settings} places={places} bot={bot} onChange={(value) => setEditing({ id: bot.id, settings: value })} />
                  <div className="d-flex gap-2">
                    <button type="submit" className="btn btn-sm btn-primary" disabled={busy}>{t('bots.save')}</button>
                    <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing(null)}>{t('bots.cancel')}</button>
                  </div>
                </form>
              )}
            </li>
          ))}
        </ul>
      )}
      <h3 id="org-bots-new" className="h6 mt-3">{t('bots.new')}</h3>
      <form onSubmit={create} aria-labelledby="org-bots-new">
        <Field label={t('bots.name')} hint={t('bots.nameHint')} placeholder={t('bots.namePlaceholder')} value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
        <Settings value={settings} places={places} onChange={setSettings} />
        <button type="submit" className="btn btn-primary" disabled={busy || !name.trim()}>{t('bots.create')}</button>
      </form>
    </section>
  );
}

function Settings({ value, places, bot, onChange }: { value: api.BotSettings; places: ChoosableBotPlaces | null; bot?: BotResponse; onChange: (value: api.BotSettings) => void }) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <>
      <Field label={t('bots.description')} value={value.description} maxLength={300} onChange={(e) => onChange({ ...value, description: e.target.value })} />
      <div className="form-check">
        <input id={`${id}-add`} type="checkbox" className="form-check-input" aria-describedby={`${id}-hint`} checked={value.managersMayAdd} onChange={(e) => onChange({ ...value, managersMayAdd: e.target.checked })} />
        <label htmlFor={`${id}-add`} className="form-check-label">{t('bots.managersMayAdd')}</label>
        <div id={`${id}-hint`} className="form-text mt-0">{t('bots.managersHint')}</div>
      </div>
      <div className="form-check mb-3">
        <input id={`${id}-direct`} type="checkbox" className="form-check-input" checked={value.directChats} onChange={(e) => onChange({ ...value, directChats: e.target.checked })} />
        <label htmlFor={`${id}-direct`} className="form-check-label">{t('bots.directChats')}</label>
      </div>
      {!bot?.ai && (
        <div className="form-check mb-3">
          <input id={`${id}-ai`} type="checkbox" className="form-check-input" aria-describedby={`${id}-ai-hint`} checked={value.ai !== null}
            onChange={(e) => onChange({ ...value, ai: e.target.checked ? { groups: false, support: false, knowledge: false, workspaceIds: [], channelIds: [] } : null })} />
          <label htmlFor={`${id}-ai`} className="form-check-label">{t('bots.ai')}</label>
          <div id={`${id}-ai-hint`} className="form-text mt-0">{t(bot ? 'bots.aiHintExisting' : 'bots.aiHint')}</div>
        </div>
      )}
      {value.ai && <BotPlaces value={value.ai} choosable={places} current={bot?.ai ?? null} onChange={(ai) => onChange({ ...value, ai })} />}
    </>
  );
}
