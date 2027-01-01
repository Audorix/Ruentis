import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import type { BotAi, ChoosableBotPlaces } from '../../shared/api/contracts';
import type { AiLimits } from '../bots/botsApi';
import { ChannelChoice } from './ChannelChoice';

/** Phase 96: where an AI assistant may work. Nothing is chosen at first. */
export function BotPlaces({ value, choosable, current, onChange }: {
  value: AiLimits;
  /** null while they load. */
  choosable: ChoosableBotPlaces | null;
  /** As it is saved, perhaps with places the person cannot see. */
  current: BotAi | null;
  onChange: (value: AiLimits) => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const check = (name: string, label: string, hint: string | null, checked: boolean, change: (checked: boolean) => void) => (
    <div key={name} className="form-check">
      <input id={`${id}-${name}`} type="checkbox" className="form-check-input" aria-describedby={hint ? `${id}-${name}-hint` : undefined} checked={checked} onChange={(e) => change(e.target.checked)} />
      <label htmlFor={`${id}-${name}`} className="form-check-label text-break">{label}</label>
      {hint && <div id={`${id}-${name}-hint`} className="form-text mt-0">{hint}</div>}
    </div>
  );
  return (
    <>
      <fieldset className="mb-3">
        <legend className="form-label fs-6">{t('bots.places')}</legend>
        <p className="cx-muted small">{t('bots.placesHint')}</p>
        {choosable?.workspaces.map((w) => check(w.id, t('bots.workspace', { name: w.name }), null, value.workspaceIds.includes(w.id), (on) =>
          onChange({ ...value, workspaceIds: on ? [...value.workspaceIds, w.id] : value.workspaceIds.filter((k) => k !== w.id) })))}
        {check('groups', t('bots.groupsLong'), null, value.groups, (groups) => onChange({ ...value, groups }))}
        {check('support', t('bots.supportLong'), t('bots.supportHint'), value.support, (support) => onChange({ ...value, support }))}
        <ChannelChoice legend={t('bots.channels')} hint={t('bots.channelsHint')} choosable={choosable?.channels ?? null}
          current={(current?.channels ?? []).map((c) => ({ ...c, archived: false }))} chosen={value.channelIds} onChange={(channelIds) => onChange({ ...value, channelIds })} />
      </fieldset>
      <div className="mb-3">
        {check('knowledge', t('bots.knowledge'), t('bots.knowledgeHint'), value.knowledge, (knowledge) => onChange({ ...value, knowledge }))}
      </div>
    </>
  );
}
