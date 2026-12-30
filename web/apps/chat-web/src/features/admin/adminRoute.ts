/** The pages of the administration, their permissions and their addresses. */

export const tabs = ['overview', 'users', 'organizations', 'groups', 'roles', 'providers', 'branding', 'settings', 'protection', 'reports', 'audit'] as const;
export type Tab = (typeof tabs)[number];

/** How the side navigation arranges them (redesign 2026-12). */
export const tabGroups: { key: 'workspace' | 'system' | 'oversight'; tabs: Tab[] }[] = [
  { key: 'workspace', tabs: ['overview', 'users', 'organizations', 'groups', 'roles'] },
  { key: 'system', tabs: ['providers', 'branding', 'settings'] },
  { key: 'oversight', tabs: ['protection', 'reports', 'audit'] },
];

export const tabPermission: Record<Tab, string> = {
  overview: 'installation.read',
  users: 'users.read',
  organizations: 'organizations.read',
  reports: 'users.manage',
  roles: 'roles.read',
  groups: 'groups.read',
  settings: 'settings.read',
  providers: 'providers.read',
  branding: 'settings.read',
  protection: 'installation.read',
  audit: 'audit.read',
};

/** "/admin?tab=settings&group=audit"; empty values are left out. */
export function adminUrl(tab: Tab, params: Record<string, string | null | undefined> = {}): string {
  const query = new URLSearchParams({ tab });
  for (const [key, value] of Object.entries(params)) if (value) query.set(key, value);
  return `/admin?${query.toString()}`;
}
