import type { AppCompatibilityResponse } from '@contracts';
import { shortDate } from '../i18n';
import { checkVersions, isOlder, neededLevel, nextNeeded, serverHas, serverLevels, storePage } from '../versions';

declare const __dirname: string;
const { readFileSync } = jest.requireActual('fs') as { readFileSync: (path: string, encoding: string) => string };
const { join } = jest.requireActual('path') as { join: (...parts: string[]) => string };

const server = (change: Partial<AppCompatibilityResponse> = {}) => ({
  app: { apiLevel: 2, minimumVersion: '1.3.0', nextMinimumVersion: null, nextMinimumFrom: null, ...change },
});
const levels = [
  { level: 1, version: '2.0', released: '2027-01-10' },
  { level: 2, version: '2.1', released: '2027-06-01' },
  { level: 3, version: '2.2', released: '2027-09-01' },
];
const needs = { level: 2, next: null, levels };

describe('which side is too old', () => {
  it('lets a matching pair work', () => {
    expect(checkVersions(server(), '1.3.0', needs)).toEqual({ state: 'ok' });
  });

  it('says nothing before the server answered', () => {
    expect(checkVersions(null, '1.3.0', needs)).toEqual({ state: 'ok' });
  });

  it('stops an app the server no longer accepts', () => {
    expect(checkVersions(server({ minimumVersion: '1.10.0' }), '1.9.2', needs)).toEqual({ state: 'appTooOld', needs: '1.10.0' });
  });

  it('stops at a server that is too old, also one that says nothing about the app', () => {
    expect(checkVersions(server({ apiLevel: 1 }), '1.3.0', needs)).toEqual({ state: 'serverTooOld', needs: '2.1' });
    expect(checkVersions({}, '1.3.0')).toEqual({ state: 'serverTooOld', needs: '2.0' });
  });

  it('announces both changes before they apply', () => {
    expect(checkVersions(server({ nextMinimumVersion: '2.0.0', nextMinimumFrom: '2028-01-31' }), '1.3.0', needs)).toEqual({ state: 'appAging', needs: '2.0.0', from: '2028-01-31' });
    expect(checkVersions(server({ nextMinimumVersion: '1.3.0' }), '1.3.0', needs)).toEqual({ state: 'ok' });
    expect(checkVersions(server(), '1.3.0', { ...needs, next: { level: 3, from: '2028-09-01' } })).toEqual({ state: 'serverAging', needs: '2.2', from: '2028-09-01' });
  });

  it('works with a server newer than the app knows', () => {
    expect(checkVersions(server({ apiLevel: 99 }), '1.3.0', needs)).toEqual({ state: 'ok' });
  });

  it('never locks anybody out over a version it cannot read', () => {
    expect(checkVersions(server({ minimumVersion: 'soon' }), '1.3.0', needs)).toEqual({ state: 'ok' });
    expect(checkVersions(server(), null, needs)).toEqual({ state: 'ok' });
  });
});

it('compares versions by number', () => {
  expect(isOlder('1.9.2', '1.10.0')).toBe(true);
  expect(isOlder('1.10.0', '1.9.2')).toBe(false);
  expect(isOlder('2.0', '2.0.0')).toBe(false);
  expect(isOlder('2.0.0-rc.1', '2.0.1')).toBe(true);
});

it('hides what the server lacks', () => {
  expect(serverHas(server(), 2)).toBe(true);
  expect(serverHas(server(), 3)).toBe(false);
  expect(serverHas({}, 1)).toBe(false);
  expect(serverHas(null, 1)).toBe(false);
});

it('knows the store pages', () => {
  expect(storePage('android', null)).toContain('id=com.audorix.knocktwice');
  expect(storePage('ios', '123')).toBe('https://apps.apple.com/app/id123');
  expect(storePage('ios', null)).toBeNull();
});

it('shows a day as that day in every time zone', () => {
  expect(shortDate('2028-01-31', 'en')).toContain('31');
  expect(shortDate('2028-01-31', 'es')).toContain('31');
});

describe('the rules of docs/development/app-versions.md', () => {
  const source = readFileSync(join(__dirname, '../../../src/Api/Audorix.KnockTwice.Api/AppCompatibility.cs'), 'utf8');
  const appVersion = /version: '([^']+)'/.exec(readFileSync(join(__dirname, '../../app.config.ts'), 'utf8'))![1]!;
  const serverLevel = Number(/int ApiLevel = (\d+);/.exec(source)![1]);
  const minimum = /string MinimumVersion = "([^"]+)";/.exec(source)![1]!;

  it('lists every level of the server, in order', () => {
    expect(serverLevels.map((l) => l.level)).toEqual(Array.from({ length: serverLevel }, (_, i) => i + 1));
  });

  it('keeps this app and this server working together', () => {
    expect(isOlder(appVersion, minimum)).toBe(false);
    expect(neededLevel).toBeLessThanOrEqual(serverLevel);
  });

  it('needs a later server only 12 months after its release', () => {
    for (const [level, day] of [[neededLevel, new Date().toISOString().slice(0, 10)], ...(nextNeeded ? [[(nextNeeded as { level: number }).level, (nextNeeded as { from: string }).from]] : [])] as [number, string][]) {
      if (level === 1) continue; // the first app
      const released = serverLevels.find((l) => l.level === level)!.released;
      expect(released).not.toBeNull();
      expect(`${Number(released!.slice(0, 4)) + 1}${released!.slice(4)}` <= day).toBe(true);
    }
  });
});
