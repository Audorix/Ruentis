import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { WidgetAssistant, WidgetAssistantOption } from '../../shared/api/contracts';
import { Field } from '../../shared/components/Field';
import * as api from './widgetsApi';

export interface AssistantForm {
  id: string;
  name: string;
  /** For the organization's own AI assistant; null until they were changed. */
  questions?: string[];
}

/** Phase 101: the organization's own AI assistant. */
const agentId = 'ruentis:agent';
const maxQuestions = 5;

export const assistantForm = (assistant: WidgetAssistant | null | undefined): AssistantForm => ({ id: assistant?.id ?? '', name: assistant?.name ?? '' });

/** Phase 176: who answers first, an assistant or people. Shown only when a module of this server brings an assistant, or an owner allowed the organization's own (Phase 101). */
export function WidgetAssistantField({ organizationId, current, value, onChange }: {
  organizationId: string;
  current: WidgetAssistant | null;
  value: AssistantForm;
  onChange: (value: AssistantForm) => void;
}) {
  const { t } = useTranslation();
  const [options, setOptions] = useState<WidgetAssistantOption[]>([]);
  useEffect(() => {
    let left = false;
    api.listAssistants(organizationId).then((list) => !left && setOptions(list), () => undefined);
    return () => {
      left = true;
    };
  }, [organizationId]);

  if (options.length === 0 && !current) return null;
  const chosen = options.find((o) => o.id === value.id);
  // The one in use stays in the list while its module does not work.
  const missing = current && !options.some((o) => o.id === current.id) ? current : null;
  return (
    <div className="mb-3">
      <label htmlFor="widget-assistant" className="form-label">{t('widgets.assistant.label')}</label>
      <select id="widget-assistant" className="form-select" value={value.id} aria-describedby="widget-assistant-hint"
        onChange={(e) => {
          const option = options.find((o) => o.id === e.target.value);
          // Its name and questions are the same in all website chats.
          onChange(option?.questions ? { id: option.id, name: option.name || value.name || t('widgets.assistant.defaultName'), questions: option.questions }
            : { id: e.target.value, name: value.name || t('widgets.assistant.defaultName') });
        }}>
        <option value="">{t('widgets.assistant.none')}</option>
        {options.map((o) => <option key={o.id} value={o.id}>{o.questions ? t('widgets.agent.option') : o.name}</option>)}
        {missing && <option value={missing.id}>{missing.id === agentId ? t('widgets.agent.missing') : t('widgets.assistant.missing', { id: missing.id })}</option>}
      </select>
      <div id="widget-assistant-hint" className="form-text">
        {chosen && <p className="mb-1">{chosen.questions ? t('widgets.agent.hint') : chosen.description}</p>}
        {missing && value.id === missing.id && <p className="mb-1">{t(missing.id === agentId ? 'widgets.agent.notReady' : 'widgets.assistant.notReady')}</p>}
        {value.id !== agentId && <p className="mb-0">{t('widgets.assistant.hint')}</p>}
      </div>
      {value.id && (
        <Field label={t('widgets.assistant.name')} maxLength={80} value={value.name} onChange={(e) => onChange({ ...value, name: e.target.value })} className="mt-2" />
      )}
      {chosen?.questions && (
        <div className="mt-2">
          <label htmlFor="widget-agent-questions" className="form-label">{t('widgets.agent.questions')}</label>
          <textarea id="widget-agent-questions" className="form-control" rows={maxQuestions} value={(value.questions ?? chosen.questions).join('\n')} aria-describedby="widget-agent-questions-hint"
            onChange={(e) => onChange({ ...value, questions: e.target.value.split('\n') })} />
          <p id="widget-agent-questions-hint" className="form-text mb-0">{t('widgets.agent.questionsHint', { count: maxQuestions })}</p>
        </div>
      )}
    </div>
  );
}
