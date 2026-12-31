import { useEffect, useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { AvailableBotResponse, UserSummary } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import { addBot, listAvailableBots } from './botsApi';

/** Phase 170: for whoever manages a group or channel. Shows nothing while there is no bot to add. */
export function AddBot({ organizationId, conversationId, members, onAdded }: {
  organizationId: string;
  conversationId: string;
  members: readonly UserSummary[];
  onAdded: () => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const [bots, setBots] = useState<AvailableBotResponse[]>([]);
  const [chosen, setChosen] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    let current = true;
    listAvailableBots(organizationId).then((list) => current && setBots(list), () => current && setBots([]));
    return () => {
      current = false;
    };
  }, [organizationId]);

  const candidates = bots.filter((bot) => bot.mayAdd && !members.some((m) => m.id === bot.userId));
  if (candidates.length === 0 && error === null) return null;

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await addBot(conversationId, chosen);
      setChosen('');
      onAdded();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };
  const description = candidates.find((bot) => bot.id === chosen)?.description;

  return (
    <form className="mt-3" onSubmit={(event) => void submit(event)}>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <label htmlFor={id} className="form-label">{t('bots.choose')}</label>
      <div className="d-flex flex-wrap gap-2">
        <select id={id} className="form-select w-auto" aria-describedby={`${id}-hint`} value={chosen} onChange={(e) => setChosen(e.target.value)}>
          <option value="">{t('bots.chooseOne')}</option>
          {candidates.map((bot) => <option key={bot.id} value={bot.id}>{bot.name}</option>)}
        </select>
        <button type="submit" className="btn btn-outline-primary" disabled={busy || !chosen}>{t('bots.add')}</button>
      </div>
      <div id={`${id}-hint`} className="form-text">
        {description && <span className="d-block">{description}</span>}
        {t('bots.addHint')}
      </div>
    </form>
  );
}
