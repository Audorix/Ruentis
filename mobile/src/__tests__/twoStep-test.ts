import { ApiClient, ApiError } from '../api/client';
import { ruentis } from '../api/ruentis';
import { errorText, twoStepTexts } from '../i18n';
import { afterFailure } from '../twoStep';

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
  });
});
