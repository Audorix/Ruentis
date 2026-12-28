/** Quick times for "send later" and "remind me", shared by the web and mobile apps (Phase 145). */

export interface TimeChoice {
  key: 'in20' | 'in60' | 'in180' | 'tomorrow' | 'monday';
  at: Date;
}

/** In 20 min, 1 h, 3 h; tomorrow 9:00; next Monday 9:00 (local time). */
export function presetTimes(now = new Date()): TimeChoice[] {
  const minutes = (n: number) => new Date(now.getTime() + n * 60_000);
  const tomorrow = new Date(now);
  tomorrow.setDate(now.getDate() + 1);
  tomorrow.setHours(9, 0, 0, 0);
  const monday = new Date(now);
  monday.setDate(now.getDate() + (((8 - now.getDay()) % 7) || 7));
  monday.setHours(9, 0, 0, 0);
  return [
    { key: 'in20', at: minutes(20) },
    { key: 'in60', at: minutes(60) },
    { key: 'in180', at: minutes(180) },
    { key: 'tomorrow', at: tomorrow },
    { key: 'monday', at: monday },
  ];
}
