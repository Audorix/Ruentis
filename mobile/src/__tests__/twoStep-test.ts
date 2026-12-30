import { ApiClient, ApiError } from '../api/client';
import { ruentis } from '../api/ruentis';
import { errorText, rememberDeviceText, twoStepTexts } from '../i18n';
import { isRetryable } from '../localStore';
import { afterFailure, heldBackText, noticeText } from '../twoStep';

const refused = (code: string) => new ApiError('http', { status: 401, code });

describe('two-step sign-in', () => {
  it('asks for the code when the password was right, without an error', () => {
    expect(afterFailure(refused('two_step_required'), false)).toEqual({ step: 'code', error: null });
  });

  it('stays on the code after a wrong one or without a connection', () => {
    const wrong = refused('two_step_code_invalid');
    expect(afterFailure(wrong, true)).toEqual({ step: 'code', error: wrong });
    const offline = new ApiError('network');
    expect(afterFailure(offline, true)).toEqual({ step: 'code', error: offline });
  });

  it('starts again once the account is locked, and says so', () => {
    for (const code of ['two_step_locked', 'invalid_credentials']) {
      const next = afterFailure(refused(code), true);
      expect(next.step).toBe('password');
      expect(errorText(next.error, 'en')).toBe('Too many wrong attempts. Please wait a while and try again.');
    }
  });

  it('keeps the usual message for a wrong password', () => {
    const wrong = refused('invalid_credentials');
    expect(afterFailure(wrong, false)).toEqual({ step: 'password', error: wrong });
  });

  it('sends the code with the password', async () => {
    const bodies: unknown[] = [];
    const answer = (body: unknown) => ({ ok: true, status: 200, headers: new Headers({ 'content-type': 'application/json' }), json: async () => body, text: async () => JSON.stringify(body) });
    const api = new ApiClient('https://x', (async (url: string, init?: RequestInit) => {
      if (url.endsWith('/csrf')) return answer({ token: 't', headerName: 'X-CSRF-TOKEN' });
      bodies.push(JSON.parse(String(init?.body)));
      return answer({ id: '1' });
    }) as unknown as typeof fetch);
    await ruentis.signIn(api, 'ada@example.org', 'a password', '123456');
    expect(bodies).toEqual([{ email: 'ada@example.org', password: 'a password', rememberMe: true, code: '123456' }]);
    expect(twoStepTexts.code).toBeTruthy();
    await ruentis.signIn(api, 'ada@example.org', 'a password', '654321', true);
    expect(bodies[1]).toMatchObject({ code: '654321', rememberDevice: true });
  });

  it('says for how long a device is not asked again (Phase 157)', () => {
    expect(rememberDeviceText(30, 'en')).toBe("Don't ask for a code on this device for 30 days");
    expect(rememberDeviceText(1, 'es')).toBe('No pedir un código en este dispositivo durante 1 día');
  });
});

describe('two-step sign-in is required (Phase 156)', () => {
  const organization = (name: string, due: boolean, from = '2027-01-15') => ({ id: name, name, from, due });
  const rule = (organizations: ReturnType<typeof organization>[], action: 'setUp' | 'signInAgain' | 'addPassword' = 'setUp') =>
    ({ action, from: '2027-01-15', appBlocked: organizations.some((o) => o.due), administrationBlocked: false, forAdministrators: false, organizations });

  it('says who asks for it and what to do', () => {
    const text = heldBackText(rule([organization('Acme', true), organization('Later Ltd', false)]), 'en');
    expect(text.who).toBe('Acme requires two-step sign-in from its members.');
    expect(text.what).toMatch(/Set it up now/);
    expect(heldBackText(rule([organization('Acme', true), organization('Iberia', true)], 'signInAgain'), 'es').who)
      .toBe('Acme e Iberia exigen la verificación en dos pasos a sus miembros.');
  });

  it('tells before the day, with the first of the days', () => {
    expect(noticeText(rule([organization('Acme', false, '2027-02-01'), organization('Globex', false)]), 'en')).toBe('From January 15, 2027, Acme and Globex require two-step sign-in.');
    expect(noticeText(rule([organization('Acme', true)]), 'en')).toBeNull();
    // Only administrators need it, for a page the app does not have.
    expect(noticeText({ ...rule([]), forAdministrators: true }, 'en')).toBeNull();
  });

  it('notices when the server holds the person back, and keeps their messages waiting', async () => {
    const refusal = { ok: false, status: 403, headers: new Headers({ 'content-type': 'application/problem+json' }), json: async () => ({ code: 'two_step_setup_required' }) };
    const api = new ApiClient('https://x', (async () => refusal) as unknown as typeof fetch);
    const held = jest.fn();
    api.onHeldBack = held;
    const error = await api.get('/api/v1/conversations').catch((e: unknown) => e);
    expect(held).toHaveBeenCalledTimes(1);
    expect(isRetryable(error)).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 403, code: 'forbidden' }))).toBe(false);
  });
});
