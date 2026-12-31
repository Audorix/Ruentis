import { useMemo } from 'react';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { weekdays } from '../widgets/BusinessHoursEditor';
import type { RecurrenceSchedule } from './recurringApi';

/** Every week on today's weekday at 9:00, in this browser's time zone. */
export function defaultSchedule(now = new Date()): RecurrenceSchedule {
  return {
    frequency: 'weekly', weekdays: [weekdays[(now.getDay() + 6) % 7]!], dayOfMonth: null, time: '09:00',
    timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC',
  };
}

export const isComplete = (s: RecurrenceSchedule) =>
  !!s.time && !!s.timeZone.trim() && (s.frequency !== 'weekly' || !!s.weekdays?.length) && (s.frequency !== 'monthly' || (s.dayOfMonth! >= 1 && s.dayOfMonth! <= 31));

/** For example "Every week on Monday, Friday at 09:00 (Europe/Madrid)". */
export function describeSchedule(s: RecurrenceSchedule, t: TFunction): string {
  const days = weekdays.filter((d) => s.weekdays?.includes(d)).map((d) => t(`widgets.hours.days.${d}`)).join(', ');
  return t(`planning.repeating.describe.${s.frequency}`, { days, day: s.dayOfMonth, time: s.time, zone: s.timeZone });
}

/** When a message repeats: how often, on which days, at what time and in which time zone. */
export function RepeatFields({ id, value, onChange }: { id: string; value: RecurrenceSchedule; onChange: (next: RecurrenceSchedule) => void }) {
  const { t } = useTranslation();
  const zones = useMemo(() => (Intl as unknown as { supportedValuesOf?: (key: string) => string[] }).supportedValuesOf?.('timeZone') ?? [], []);
  const setFrequency = (frequency: RecurrenceSchedule['frequency']) => onChange({
    ...value, frequency,
    weekdays: frequency === 'weekly' ? value.weekdays ?? defaultSchedule().weekdays : null,
    dayOfMonth: frequency === 'monthly' ? value.dayOfMonth ?? new Date().getDate() : null,
  });
  const chosen = value.weekdays ?? [];

  return (
    <>
      <div className="row g-2 mb-2">
        <div className="col-sm-6">
          <label className="form-label" htmlFor={`${id}-frequency`}>{t('planning.repeating.frequency')}</label>
          <select id={`${id}-frequency`} className="form-select" value={value.frequency} onChange={(e) => setFrequency(e.target.value as RecurrenceSchedule['frequency'])}>
            {(['daily', 'weekly', 'monthly'] as const).map((f) => <option key={f} value={f}>{t(`planning.repeating.frequencies.${f}`)}</option>)}
          </select>
        </div>
        <div className="col-sm-6">
          <label className="form-label" htmlFor={`${id}-time`}>{t('planning.repeating.time')}</label>
          <input id={`${id}-time`} type="time" className="form-control" required value={value.time} onChange={(e) => onChange({ ...value, time: e.target.value })} />
        </div>
      </div>
      {value.frequency === 'weekly' && (
        <fieldset className="mb-2">
          <legend className="form-label fs-6">{t('planning.repeating.weekdays')}</legend>
          <div className="d-flex flex-wrap gap-3">
            {weekdays.map((day) => (
              <div key={day} className="form-check mb-0">
                <input id={`${id}-${day}`} type="checkbox" className="form-check-input" checked={chosen.includes(day)}
                  onChange={(e) => onChange({ ...value, weekdays: e.target.checked ? [...chosen, day] : chosen.filter((d) => d !== day) })} />
                <label className="form-check-label" htmlFor={`${id}-${day}`}>{t(`widgets.hours.days.${day}`)}</label>
              </div>
            ))}
          </div>
        </fieldset>
      )}
      {value.frequency === 'monthly' && (
        <div className="mb-2">
          <label className="form-label" htmlFor={`${id}-day`}>{t('planning.repeating.dayOfMonth')}</label>
          <input id={`${id}-day`} type="number" min={1} max={31} required className="form-control" value={value.dayOfMonth || ''} aria-describedby={`${id}-day-hint`}
            onChange={(e) => onChange({ ...value, dayOfMonth: Number(e.target.value) })} />
          {(value.dayOfMonth ?? 0) > 28 && <div id={`${id}-day-hint`} className="form-text">{t('planning.repeating.shortMonths')}</div>}
        </div>
      )}
      <div className="mb-3">
        <label className="form-label" htmlFor={`${id}-zone`}>{t('widgets.hours.timeZone')}</label>
        <input id={`${id}-zone`} className="form-control" required maxLength={64} list={`${id}-zones`} value={value.timeZone} onChange={(e) => onChange({ ...value, timeZone: e.target.value })} />
        <datalist id={`${id}-zones`}>{zones.map((z) => <option key={z} value={z} />)}</datalist>
      </div>
    </>
  );
}
