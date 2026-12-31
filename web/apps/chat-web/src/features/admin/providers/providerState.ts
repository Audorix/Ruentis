import type { NavIconName } from '../../../shared/components/NavIcon';
import type { AiTranslationProviderProfile, AdminOverview, ProviderGroup } from '../adminApi';
import { databaseName, type Tone } from '../ui';

export type ProviderKey = 'database' | 'search' | ProviderGroup['name'];

export const providerIcons: Record<ProviderKey, NavIconName> = {
  database: 'database', storage: 'folder', search: 'search', scanning: 'shield', captcha: 'user',
  email: 'mail', queue: 'headset', ai: 'globe', speech: 'mic', assistants: 'message-dots', embeddings: 'search',
};

export const providerCategories: { key: 'infrastructure' | 'security' | 'communication' | 'ai'; providers: ProviderKey[] }[] = [
  { key: 'infrastructure', providers: ['database', 'storage', 'search'] },
  { key: 'security', providers: ['scanning', 'captcha'] },
  { key: 'communication', providers: ['email', 'queue'] },
  { key: 'ai', providers: ['ai', 'speech', 'assistants', 'embeddings'] },
];

/** The outcome of the last test of a provider while this page is open; the server keeps no history. */
export interface ProviderTest {
  outcome: string;
  at: Date;
  /** The test used values that were not saved: it says nothing about the service as it runs. */
  unsaved: boolean;
}

export type ProviderState = 'operational' | 'warning' | 'failed' | 'notTested' | 'notConfigured' | 'restartRequired';

export const stateTone: Record<ProviderState, Tone> = {
  operational: 'good', warning: 'warn', failed: 'bad', notTested: 'neutral', notConfigured: 'neutral', restartRequired: 'info',
};

/** The selected provider of a group: its "…:Provider" field. */
export const providerOf = (group: ProviderGroup) => {
  const field = group.fields.find((f) => f.key.endsWith(':Provider'));
  return field && field.value !== null && field.value !== '' ? String(field.value) : null;
};

export const isOff = (name: string | null) => !name || ['none', 'disabled', 'off'].includes(name.toLowerCase());

/** Outcomes that prove the service answered; "valid" only says the values are well formed. */
export const succeeded = (outcome: string) => outcome === 'ok' || outcome === 'ok_encryption_unknown' || outcome === 'sent';
export const inconclusive = (outcome: string) => outcome === 'valid' || outcome === 'disabled';

/** What is known about a service. Only a test that succeeded, as saved, makes it operational. */
export function stateOf(facts: { off: boolean; protection?: boolean; restartRequired: boolean; test: ProviderTest | undefined }): ProviderState {
  const outcome = facts.test && !facts.test.unsaved ? facts.test.outcome : null;
  if (outcome && !succeeded(outcome) && !inconclusive(outcome)) return 'failed';
  if (facts.restartRequired) return 'restartRequired';
  if (facts.off) return facts.protection ? 'warning' : 'notConfigured';
  return outcome && succeeded(outcome) ? 'operational' : 'notTested';
}

export interface ProviderEntry {
  key: ProviderKey;
  /** The product or profile in use; null while nothing is chosen. */
  implementation: string | null;
  off: boolean;
  state: ProviderState;
}

export function providerEntries({ overview, groups, search, profiles, tests }: {
  overview: AdminOverview | null;
  groups: readonly ProviderGroup[];
  search: { provider: string; enabled: boolean } | null;
  profiles: readonly AiTranslationProviderProfile[] | null;
  tests: Partial<Record<ProviderKey, ProviderTest>>;
}): ProviderEntry[] {
  const entries: ProviderEntry[] = [];
  // The overview is read from the database: having it proves that the database answered.
  if (overview) entries.push({ key: 'database', implementation: databaseName(overview.databaseProvider), off: false, state: 'operational' });
  for (const group of groups) {
    const active = group.name === 'ai' ? profiles?.find((profile) => profile.active) : undefined;
    // These run on a built-in default when nothing is configured.
    const builtIn = { search: search?.provider, storage: overview?.storageProvider, queue: 'Database' } as Partial<Record<ProviderKey, string>>;
    const name = active ? `${active.name} · ${active.provider}` : providerOf(group) ?? builtIn[group.name] ?? null;
    const off = group.name === 'scanning' && overview ? !overview.scanningEnabled
      : group.name === 'search' && search ? !search.enabled
        : !active && isOff(name);
    entries.push({
      key: group.name,
      implementation: name,
      off,
      state: stateOf({ off, protection: group.name === 'scanning', restartRequired: group.restartRequired, test: tests[group.name] }),
    });
  }
  // Older servers do not list search among the provider groups: its status is shown on its own.
  if (search && !groups.some((group) => group.name === 'search')) {
    entries.push({ key: 'search', implementation: search.provider, off: !search.enabled, state: stateOf({ off: !search.enabled, restartRequired: false, test: undefined }) });
  }
  return entries;
}
