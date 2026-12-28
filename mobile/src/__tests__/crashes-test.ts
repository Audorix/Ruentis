import { CrashLog, describe as inWords, withoutPrivate } from '@/crashLog';
import type { Backing } from '@/localStore';
import { isWide, openChat } from '@/wide';

const phone = { platform: 'android', appVersion: '1.3.0', build: '7', osVersion: '15', device: 'Google Pixel 8' };
const server = 'https://chat.example.com';

function memory(): Backing & { text: string | null } {
  const kept = {
    text: null as string | null,
    read: () => kept.text,
    write: (text: string | null) => {
      kept.text = text;
    },
  };
  return kept;
}

function failure(message: string, name = 'Error', stack = ''): Error {
  const error = new Error(message);
  error.name = name;
  error.stack = `${name}: ${message}\n${stack}`;
  return error;
}

test('a crash is kept until the next start, with the page but not which chat', () => {
  const file = memory();
  const log = new CrashLog(file, phone);
  log.at(['conversations', '[id]'], server);
  log.record(failure('boom', 'TypeError', '    at render (address at index.android.bundle:1:99)'));

  const next = new CrashLog(file, phone);
  expect(next.waiting(server)).toEqual({
    ...phone, screen: '/conversations/[id]', name: 'TypeError', message: 'boom', stack: 'at render (address at index.android.bundle:1:99)',
  });
  // Another company's server is not told.
  expect(next.waiting('https://other.example.com')).toBeNull();
  expect(next.waiting(null)).toBeNull();
  next.forget();
  expect(new CrashLog(file, phone).waiting(server)).toBeNull();
  expect(file.text).toBeNull();
});

test('"never" keeps nothing, and "always" is remembered', () => {
  const file = memory();
  const log = new CrashLog(file, phone);
  log.at(['settings'], server);
  log.record(failure('one'));
  log.choose('never');
  expect(log.waiting(server)).toBeNull();
  log.record(failure('two'));
  expect(new CrashLog(file, phone).waiting(server)).toBeNull();
  log.choose('always');
  log.record(failure('three'));
  const next = new CrashLog(file, phone);
  expect([next.choice(), next.waiting(server)?.message]).toEqual(['always', 'three']);
});

test('a damaged file counts as no report, and a full phone does not stop the app', () => {
  const file = memory();
  file.text = '{"choice":"sometimes","crash":{"report":7}}';
  const log = new CrashLog(file, phone);
  expect([log.choice(), log.waiting(server)]).toEqual(['ask', null]);
  file.write = () => {
    throw new Error('full');
  };
  expect(() => log.record(failure('x'))).not.toThrow();
});

test('what somebody wrote does not get into a report', () => {
  expect(withoutPrivate('Unexpected token in "Meet me at 5, Ana"')).toBe('Unexpected token in "…"');
  expect(withoutPrivate('GET https://chat.example.com/api/v1/x?q=1 failed for ana@example.org')).toBe('GET … failed for …');
  expect(withoutPrivate('No chat 0198f3a2-1111-7222-8333-444455556666 (4915112345678)')).toBe('No chat … (…)');
  expect(withoutPrivate("Cannot read property 'title' of undefined", true)).toBe("Cannot read property 'title' of undefined");
  expect(withoutPrivate("Cannot read property 'hello Ana' of undefined", true)).toBe("Cannot read property '…' of undefined");
  const said = inWords(failure('Bad text "secret"', 'SyntaxError', '    at parse (/data/app/com.ruentis.app/base.apk/index.android.bundle:1:5)\nsecret line\n    at f (file:///var/x/main.jsbundle:1:6)'));
  expect(said.stack).toBe('at parse (index.android.bundle:1:5)\nat f (main.jsbundle:1:6)');
  expect(JSON.stringify(said)).not.toContain('secret');
  // Things that are not errors can be thrown too.
  expect(inWords({ body: 'secret' })).toEqual({ name: 'Error', message: '', stack: '' });
  expect(inWords('plain')).toEqual({ name: 'Error', message: 'plain', stack: '' });
});

test('the list stands beside the page on tablets and unfolded phones only', () => {
  expect([isWide(800, 1280), isWide(1280, 800), isWide(720, 748)]).toEqual([true, true, true]);
  expect([isWide(412, 915), isWide(915, 412), isWide(600, 960)]).toEqual([false, false, false]);
  expect([openChat('/conversations/c1'), openChat('/conversations/c1/thread/m1'), openChat('/conversations/archived'), openChat('/conversations')]).toEqual(['c1', 'c1', null, null]);
});
