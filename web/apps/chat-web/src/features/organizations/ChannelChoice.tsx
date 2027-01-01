import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ChoosableChannelResponse, ServiceAccountChannelResponse } from '../../shared/api/contracts';
import { Field } from '../../shared/components/Field';

const filterFrom = 9;

interface Props {
  legend?: string;
  hint?: string;
  /** null while they load. */
  choosable: ChoosableChannelResponse[] | null;
  /** Chosen before, perhaps by someone else: can be kept or taken away. */
  current?: ServiceAccountChannelResponse[];
  chosen: string[];
  onChange: (channelIds: string[]) => void;
}

/** The channels where a service account may post (Phase 177) or an AI assistant may be added (Phase 96). */
export function ChannelChoice({ legend, hint, choosable, current = [], chosen, onChange }: Props) {
  const { t } = useTranslation();
  const id = useId();
  const [filter, setFilter] = useState('');
  const others = choosable === null ? [] : current.filter((c) => !choosable.some((k) => k.id === c.id));
  const all = [
    ...others.map((c) => ({ id: c.id, name: c.name ? `#${c.name}` : t('integrations.accounts.hiddenChannel'), note: c.archived ? t('integrations.accounts.archived') : '' })),
    ...(choosable ?? []).map((c) => ({ id: c.id, name: `#${c.name}`, note: c.workspace })),
  ];
  const wanted = filter.trim().toLocaleLowerCase();
  const shown = all.filter((c) => `${c.name} ${c.note}`.toLocaleLowerCase().includes(wanted));

  return (
    <fieldset className="mb-3">
      <legend className="form-label fs-6">{legend ?? t('integrations.accounts.postIn')}</legend>
      <p className="cx-muted small">{hint ?? t('integrations.accounts.postHint')}</p>
      {all.length >= filterFrom && <Field label={t('integrations.accounts.findChannel')} value={filter} onChange={(e) => setFilter(e.target.value)} />}
      {choosable !== null && all.length === 0 && <p>{t('integrations.accounts.noChannels')}</p>}
      <div className="overflow-auto" style={{ maxHeight: '14rem' }}>
        {shown.map((c) => (
          <div key={c.id} className="form-check">
            <input id={`${id}-${c.id}`} type="checkbox" className="form-check-input" checked={chosen.includes(c.id)}
              onChange={(e) => onChange(e.target.checked ? [...chosen, c.id] : chosen.filter((k) => k !== c.id))} />
            <label htmlFor={`${id}-${c.id}`} className="form-check-label text-break">{c.name}{c.note && <span className="cx-muted"> · {c.note}</span>}</label>
          </div>
        ))}
      </div>
    </fieldset>
  );
}
