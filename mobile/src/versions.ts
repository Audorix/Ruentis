import type { AppCompatibilityResponse, AuthConfigurationResponse } from '@contracts';

/**
 * App and server versions (Phase 135, ADR-060). Knock Twice is self-hosted, so one app meets servers of
 * many versions. The rules for changing this file are in docs/development/app-versions.md.
 */
export interface ServerLevel {
  /** `apiLevel` in the server's configuration. */
  level: number;
  /** The first Knock Twice version with it, for people. */
  version: string;
  /** The day that version was released (YYYY-MM-DD); null until then. */
  released: string | null;
}

/** Every level so far, oldest first. */
export const serverLevels: readonly ServerLevel[] = [{ level: 1, version: '2.0', released: null }];

/** The oldest level this app works with. It may rise to a level 12 months after that level's release. */
export const neededLevel = 1;

/** The level a later app will need, to tell administrators early; null when none is planned. */
export const nextNeeded: NextNeeded | null = null;

export interface NextNeeded {
  level: number;
  /** YYYY-MM-DD */
  from: string;
}

export type VersionState =
  /** Everything works, or the server has not answered yet. */
  | { state: 'ok' }
  /** `needs` is the version to update to; `from` is the day it becomes necessary, when known. */
  | { state: 'appTooOld' | 'serverTooOld'; needs: string }
  | { state: 'appAging' | 'serverAging'; needs: string; from: string | null };

type Announced = Pick<AuthConfigurationResponse, 'app'>;

export function checkVersions(
  config: Announced | null,
  appVersion: string | null,
  needs: { level: number; next: NextNeeded | null; levels: readonly ServerLevel[] } = { level: neededLevel, next: nextNeeded, levels: serverLevels },
): VersionState {
  if (!config) return { state: 'ok' };
  const nameOf = (level: number) => needs.levels.find((l) => l.level === level)?.version ?? '';
  const server: AppCompatibilityResponse | undefined = config.app ?? undefined;
  if (server && isOlder(appVersion, server.minimumVersion)) return { state: 'appTooOld', needs: server.minimumVersion };
  // Servers before 2.0 say nothing about the app.
  const level = server?.apiLevel ?? 0;
  if (level < needs.level) return { state: 'serverTooOld', needs: nameOf(needs.level) };
  if (server?.nextMinimumVersion && isOlder(appVersion, server.nextMinimumVersion)) {
    return { state: 'appAging', needs: server.nextMinimumVersion, from: server.nextMinimumFrom ?? null };
  }
  if (needs.next && level < needs.next.level) return { state: 'serverAging', needs: nameOf(needs.next.level), from: needs.next.from };
  return { state: 'ok' };
}

/**
 * Whether the server has what came with a level. Screens hide what it lacks:
 * `serverHas(config, 2) && <NewThing />`. Not known yet counts as no.
 */
export const serverHas = (config: Announced | null, level: number): boolean => (config?.app?.apiLevel ?? 0) >= level;

/** Compares 1.10.0 and 1.9.2 by number. A version that cannot be read is not called old: nobody is locked out by mistake. */
export function isOlder(version: string | null, than: string): boolean {
  const a = numbers(version);
  const b = numbers(than);
  if (!a || !b) return false;
  for (let i = 0; i < 3; i++) {
    if (a[i] !== b[i]) return a[i]! < b[i]!;
  }
  return false;
}

function numbers(version: string | null): [number, number, number] | null {
  const match = /^(\d+)\.(\d+)(?:\.(\d+))?(?:[-+].*)?$/.exec(version ?? '');
  return match ? [Number(match[1]), Number(match[2]), Number(match[3] ?? 0)] : null;
}

/** The app's page in the store; null on an iPhone until the app has an App Store number. */
export function storePage(platform: string, applePageId: string | null): string | null {
  if (platform === 'android') return 'https://play.google.com/store/apps/details?id=com.audorix.knocktwice';
  return platform === 'ios' && applePageId ? `https://apps.apple.com/app/id${applePageId}` : null;
}
