import { ApiClient, ApiError } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { AppLock, type LockBacking } from '../appLock';
import { externalOnlyText, fieldError, passwordHint } from '../i18n';
import { squareActions } from '../profilePicture';

jest.mock('expo-image-picker', () => ({}));
jest.mock('expo-image-manipulator', () => ({ SaveFormat: {} }));
jest.mock('expo-secure-store', () => ({}));

/** The phone's safe storage, and a clock the test turns. */
function phone(saved: string | null = null) {
  const backing: LockBacking & { value: string | null } = { value: saved, read: () => backing.value, write: (v) => void (backing.value = v) };
  const clock = { now: 1_000_000 };
  return { backing, clock, start: () => new AppLock(backing, () => clock.now) };
}
const on = (after: number) => JSON.stringify({ lock: true, after, hide: true });
const owner = async () => true;
const stranger = async () => false;

describe('the app lock (Phase 143)', () => {
  it('is off until somebody turns it on, and then asks at every start', () => {
    const { start } = phone();
    const lock = start();
    expect(lock.current()).toEqual({ settings: { lock: false, after: 60, hide: false }, locked: false, covered: false, concealed: 0 });
    lock.background();
    lock.foreground();
    expect(lock.visible()).toBe(true);
    lock.change({ lock: true, hide: true });
    expect(lock.visible()).toBe(true); // it was the owner who turned it on
    expect(start().current()).toEqual({ settings: { lock: true, after: 60, hide: true }, locked: true, covered: false, concealed: 0 });
  });

  it('hides the app in the app switcher while a private chat is on the screen (Phase 144)', () => {
    const lock = phone().start();
    const first = lock.conceal();
    const second = lock.conceal();
    first();
    first();
    expect(lock.current()).toMatchObject({ settings: { hide: false }, concealed: 1 });
    second();
    expect(lock.current().concealed).toBe(0);
  });

  it('opens only for the owner of the phone', async () => {
    const lock = phone(on(60)).start();
    expect(await lock.unlock(stranger)).toBe(false);
    expect(await lock.unlock(() => Promise.reject(new Error('no sensor')))).toBe(false);
    expect(lock.visible()).toBe(false);
    expect(await lock.unlock(owner)).toBe(true);
    expect(lock.visible()).toBe(true);
  });

  it('locks after the chosen time away, and shows nothing in between', async () => {
    const { clock, start } = phone(on(60));
    const lock = start();
    await lock.unlock(owner);
    lock.background();
    expect(lock.visible()).toBe(false);
    clock.now += 59_000;
    lock.foreground();
    expect(lock.visible()).toBe(true);
    lock.background();
    clock.now += 60_000;
    lock.foreground();
    expect(lock.current()).toMatchObject({ locked: true, covered: false });
  });

  it('does not stay open because the clock was turned back', async () => {
    const { clock, start } = phone(on(900));
    const lock = start();
    await lock.unlock(owner);
    lock.background();
    clock.now -= 3_600_000;
    lock.foreground();
    expect(lock.current().locked).toBe(true);
  });

  it("does not lock again because the phone asks for the PIN in a screen of its own", async () => {
    const { start } = phone(on(0));
    const lock = start();
    expect(
      await lock.unlock(async () => {
        lock.background();
        expect(await lock.unlock(owner)).toBe(false); // one question at a time
        return true;
      }),
    ).toBe(true);
    lock.foreground();
    expect(lock.visible()).toBe(true);
    lock.background(); // "at once" locks as soon as the app is left
    expect(lock.current().locked).toBe(true);
  });

  it('forgets everything on signing out, and holds nobody up who is not signed in', () => {
    const { backing, start } = phone(on(0));
    const lock = start();
    lock.skip();
    expect(lock.visible()).toBe(true);
    expect(lock.current().settings.lock).toBe(true);
    lock.reset();
    expect(backing.value).toBeNull();
    expect(lock.current().settings).toEqual({ lock: false, after: 60, hide: false });
  });

  it('is not turned on when the phone cannot keep it, and survives damaged settings', () => {
    const lock = new AppLock({ read: () => '{broken', write: () => { throw new Error('full'); } });
    expect(lock.visible()).toBe(true);
    expect(() => lock.change({ lock: true })).toThrow('full');
    expect(lock.current().settings.lock).toBe(false);
  });
});

describe('profile and password (Phase 143)', () => {
  it('sends a square photo of the size the web makes', () => {
    expect(squareActions(900, 900)).toEqual([{ resize: { width: 512, height: 512 } }]);
    expect(squareActions(1000, 600)).toEqual([{ crop: { originX: 200, originY: 0, width: 600, height: 600 } }, { resize: { width: 512, height: 512 } }]);
  });

  it('says what is wrong beside the field', () => {
    const wrong = new ApiError('http', { status: 400, code: 'validation_failed', errors: { currentPassword: ['password_incorrect'] } });
    expect(fieldError(wrong, 'currentPassword', undefined, 'en')).toBe('The current password is incorrect.');
    expect(fieldError(wrong, 'newPassword', undefined, 'en')).toBeNull();
    expect(fieldError(new ApiError('http', { status: 400, code: 'display_name_too_long' }), 'displayName', 'display_name', 'en')).toBe('The display name is too long.');
    expect(fieldError(new ApiError('network'), 'displayName', 'display_name', 'en')).toBeNull();
    for (const code of ['handle_invalid', 'handle_taken']) {
      const text = fieldError(new ApiError('http', { status: 400, code: 'validation_failed', errors: { handle: [code] } }), 'handle', undefined, 'en');
      expect(text).not.toBe('This value is not valid.');
    }
  });

  it('explains accounts without a password', () => {
    expect(externalOnlyText(['google', 'okta'])).toContain('Google, okta');
    expect(passwordHint(12)).toContain('12');
  });

  it('names itself to the server and changes only what was changed', async () => {
    const calls: { url: string; init: RequestInit }[] = [];
    const api = new ApiClient('https://chat.test', (async (url: string, init: RequestInit) => {
      calls.push({ url, init });
      const body = url.endsWith('/csrf') ? { token: 't', headerName: 'X-CSRF-TOKEN' } : {};
      return new Response(JSON.stringify(body), { headers: { 'content-type': 'application/json' } });
    }) as unknown as typeof fetch);
    await knockTwice.saveProfile(api, 'Ana');
    await knockTwice.endSession(api, 'a/b');
    expect(JSON.parse(calls[1]!.init.body as string)).toEqual({ displayName: 'Ana' });
    expect(calls[2]).toMatchObject({ url: 'https://chat.test/api/v1/auth/sessions/a%2Fb', init: { method: 'DELETE' } });
    expect((calls[0]!.init.headers as Record<string, string>)['User-Agent']).toMatch(/^KnockTwice \((iPhone|Android)\)$/);
  });
});
