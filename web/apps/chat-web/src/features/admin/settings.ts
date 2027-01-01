import type { TFunction } from 'i18next';
import type { NavIconName } from '../../shared/components/NavIcon';
import type * as api from './adminApi';

/** How the live settings are arranged and what their numbers mean. */

export const settingGroups = ['access', 'features', 'limits', 'localization', 'audit', 'retention'] as const;
export type SettingGroup = (typeof settingGroups)[number];

export const groupIcons: Record<SettingGroup, NavIconName> = {
  access: 'user', features: 'grid', limits: 'layers', localization: 'globe', audit: 'list', retention: 'clock',
};

/** How each group's settings are arranged in cards (redesign 2026-11-24); unknown keys land in a last card. */
export const settingSections: Record<SettingGroup, { key: string; icon: NavIconName; settings: string[] }[]> = {
  access: [
    { key: 'signup', icon: 'door', settings: ['Identity:RegistrationMode', 'Organizations:AllowCreation'] },
    { key: 'twoStep', icon: 'shield', settings: ['Identity:AdministratorTwoStepFrom', 'Identity:AdministratorTwoStepByProvider'] },
    { key: 'devices', icon: 'browser', settings: ['Identity:RememberedDeviceDays', 'Identity:NewDeviceEmail'] },
    { key: 'discovery', icon: 'search', settings: ['Discovery:AllowEmailLookup', 'Discovery:AllowOrganizationDirectory'] },
  ],
  features: [
    { key: 'features', icon: 'grid', settings: ['PrivateChats:Enabled', 'Attachments:Enabled', 'Widgets:Enabled', 'Search:Enabled', 'AI:OfferToOrganizations'] },
    { key: 'notifications', icon: 'bell', settings: ['Notifications:EmailEnabled', 'Notifications:PushEnabled', 'Notifications:Phones'] },
  ],
  limits: [
    { key: 'messages', icon: 'message', settings: ['Messaging:MaxLength', 'Messaging:EditWindow', 'Notifications:EmailDelay', 'Notifications:EmailInterval'] },
    {
      key: 'attachments',
      icon: 'clip',
      settings: ['Attachments:MaxFileSize', 'Attachments:MaxPerMessage', 'Attachments:UserQuota', 'Exports:MaxFileBytes', 'Imports:MaxFileBytes', 'Conversations:MaxGroupParticipants', 'Attachments:AllowedExtensions'],
    },
    { key: 'privateChats', icon: 'lock', settings: ['PrivateChats:MaxFileSize', 'PrivateChats:MaxBytesPerChat'] },
  ],
  localization: [{ key: 'languages', icon: 'globe', settings: ['Localization:DefaultLanguage', 'Localization:SupportedLanguages'] }],
  audit: [{ key: 'audit', icon: 'list', settings: ['Audit:RetentionDays'] }],
  retention: [
    { key: 'retention', icon: 'clock', settings: ['Retention:MessageDays', 'Retention:DeletedMessageDays', 'Exports:AvailableDays', 'Retention:ClosedSessionDays', 'Retention:UnconfirmedAccountDays', 'Retention:VisitorInactiveDays'] },
  ],
};

/** The unit shown after a number: from the kind, or for counts from the setting. */
export function unitOf(setting: api.RuntimeSetting, t: TFunction): string | null {
  if (setting.kind === 'bytes') return 'MB';
  if (setting.kind === 'duration') return t('admin.units.seconds');
  if (setting.kind !== 'integer') return null;
  if (setting.key.endsWith('Days')) return t('admin.units.days');
  const units: Record<string, string> = {
    'Messaging:MaxLength': 'characters', 'Attachments:MaxPerMessage': 'files', 'Conversations:MaxGroupParticipants': 'members',
  };
  return units[setting.key] ? t(`admin.units.${units[setting.key]}`) : null;
}

/** "15 minutes", "1 hour", "2 days" for a number of seconds. */
export function humanDuration(seconds: number, t: TFunction): string {
  if (seconds > 0 && seconds % 86400 === 0) return t('admin.duration.days', { count: seconds / 86400 });
  if (seconds > 0 && seconds % 3600 === 0) return t('admin.duration.hours', { count: seconds / 3600 });
  if (seconds > 0 && seconds % 60 === 0) return t('admin.duration.minutes', { count: seconds / 60 });
  return t('admin.duration.seconds', { count: seconds });
}

/** Settings after which data is removed: a change is shown once more before it is saved. */
export const removesData = (setting: api.RuntimeSetting) => setting.group === 'retention' || setting.group === 'audit';

/** What 0 means where it is allowed: usually nothing is removed, but deleted messages go at once. */
export function zeroMeaning(setting: api.RuntimeSetting): 'admin.settings.zeroErase' | 'admin.settings.zeroKeep' | null {
  if (setting.group !== 'retention' || setting.min !== 0) return null;
  return setting.key === 'Retention:DeletedMessageDays' ? 'admin.settings.zeroErase' : 'admin.settings.zeroKeep';
}

export const sameValue = (a: unknown, b: unknown) => JSON.stringify(Array.isArray(a) ? [...a].sort() : a) === JSON.stringify(Array.isArray(b) ? [...b].sort() : b);

export interface SettingSection { key: string; icon: NavIconName; items: api.RuntimeSetting[] }

export function sectionsOf(settings: readonly api.RuntimeSetting[], group: SettingGroup): SettingSection[] {
  const inGroup = settings.filter((s) => s.group === group);
  const placed = new Set(settingSections[group].flatMap((s) => s.settings));
  const sections: SettingSection[] = settingSections[group].map(({ key, icon, settings: keys }) => ({
    key, icon, items: keys.map((k) => inGroup.find((s) => s.key === k)).filter((s): s is api.RuntimeSetting => !!s),
  }));
  const rest = inGroup.filter((s) => !placed.has(s.key));
  if (rest.length > 0) sections.push({ key: 'more', icon: 'sliders', items: rest });
  return sections.filter((s) => s.items.length > 0);
}
