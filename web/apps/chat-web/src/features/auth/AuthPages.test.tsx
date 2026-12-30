import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { useLocation } from '../../app/router';
import { AuthProvider } from './AuthContext';
import { ConnectSignInPage, ForgotPasswordPage, PasskeyForAppPage, RegisterPage, SignInPage, VerifyEmailPage, safeReturnUrl } from './AuthPages';

const user = {
  id: '0193a1b2-0000-7000-8000-000000000001',
  email: 'ada@example.org',
  emailConfirmed: true,
  displayName: 'Ada Lovelace',
  avatar: { initials: 'AL' },
  preferences: { uiLanguage: 'en' },
  hasPassword: true,
  externalProviders: [],
  roles: [],
  permissions: [],
};

const base = {
  'GET /api/v1/auth/config': () => json(200, authConfig),
  'GET /api/v1/users/me': () => json(401, { code: 'unauthorized' }),
  'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
};

describe('auth pages', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    window.history.replaceState(null, '', '/sign-in');
    await i18n.changeLanguage('en');
  });

  it('shows a localized error for wrong credentials and clears the password', async () => {
    mockFetch({ ...base, 'POST /api/v1/auth/login': () => json(401, { code: 'invalid_credentials' }) });
    const u = userEvent.setup();
    render(<AuthProvider><SignInPage /></AuthProvider>);

    await u.type(screen.getByLabelText('Email address'), 'ada@example.org');
    await u.type(screen.getByLabelText('Password'), 'wrong password');
    await u.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('The email address or password is incorrect.');
    expect(screen.getByLabelText('Password')).toHaveValue('');
  });

  it('welcomes back and can show the password while typing it', async () => {
    mockFetch(base);
    const u = userEvent.setup();
    render(<AuthProvider><SignInPage /></AuthProvider>);

    expect(screen.getByRole('heading', { level: 1, name: 'Welcome back' })).toBeInTheDocument();
    expect(screen.getByText('Sign in to continue to Ruentis.')).toBeInTheDocument();
    const password = screen.getByLabelText('Password');
    await u.type(password, 'secret words');
    expect(password).toHaveAttribute('type', 'password');
    await u.click(screen.getByRole('button', { name: 'Show password' }));
    expect(password).toHaveAttribute('type', 'text');
    await u.click(screen.getByRole('button', { name: 'Hide password' }));
    expect(password).toHaveAttribute('type', 'password');
    expect(screen.getByRole('link', { name: 'Forgot your password?' })).toHaveAttribute('href', '/forgot-password');
  });

  it('signs in, applies the account language and goes to the requested page', async () => {
    window.history.replaceState(null, '', '/sign-in?returnUrl=%2Faccount');
    mockFetch({ ...base, 'POST /api/v1/auth/login': () => json(200, { ...user, preferences: { uiLanguage: 'es' } }) });
    const u = userEvent.setup();
    render(<AuthProvider><SignInPage /></AuthProvider>);

    await u.type(screen.getByLabelText('Email address'), 'ada@example.org');
    await u.type(screen.getByLabelText('Password'), 'correct horse battery');
    await u.keyboard('{Enter}');

    await vi.waitFor(() => expect(window.location.pathname).toBe('/account'));
    // Spanish texts are loaded on demand, so the switch completes a moment after sign-in.
    await vi.waitFor(() => expect(i18n.resolvedLanguage).toBe('es'));
  });

  const signInWithPassword = async (u: ReturnType<typeof userEvent.setup>) => {
    render(<AuthProvider><SignInPage /></AuthProvider>);
    await u.type(screen.getByLabelText('Email address'), 'ada@example.org');
    await u.type(screen.getByLabelText('Password'), 'correct horse battery');
    await u.click(screen.getByRole('button', { name: 'Sign in' }));
  };

  it('asks for the code of two-step sign-in, keeps asking after a wrong one, and takes a recovery code', async () => {
    window.history.replaceState(null, '', '/sign-in?returnUrl=%2Faccount');
    const sent: { password: string; code?: string }[] = [];
    mockFetch({
      ...base,
      'POST /api/v1/auth/login': (init) => {
        const body = JSON.parse(String(init?.body));
        sent.push(body);
        if (!body.code) return json(401, { code: 'two_step_required' });
        return body.code === 'ABCDE-FGHJK' ? json(200, user) : json(401, { code: 'two_step_code_invalid' });
      },
    });
    const u = userEvent.setup();
    await signInWithPassword(u);

    const code = await screen.findByLabelText('6-digit code');
    expect(code).toHaveAttribute('autocomplete', 'one-time-code');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await u.type(code, '000000');
    await u.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('That code is not valid.');

    await u.click(screen.getByRole('button', { name: /use a recovery code/ }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await u.type(screen.getByLabelText('Recovery code'), 'ABCDE-FGHJK{Enter}');
    await vi.waitFor(() => expect(window.location.pathname).toBe('/account'));
    expect(sent.map((s) => [s.password, s.code])).toEqual([
      ['correct horse battery', undefined], ['correct horse battery', '000000'], ['correct horse battery', 'ABCDE-FGHJK'],
    ]);
  });

  describe('with a passkey', () => {
    const buffer = (text: string) => new TextEncoder().encode(text).buffer;
    const get = vi.fn();
    const withPasskeys = async (domain: string) => {
      const config = await base['GET /api/v1/auth/config']().json();
      return { ...base, 'GET /api/v1/auth/config': () => json(200, { ...config, passkeyDomain: domain }) };
    };
    beforeEach(() => {
      get.mockReset();
      get.mockResolvedValue({
        id: 'aWQx', rawId: buffer('id1'), type: 'public-key', authenticatorAttachment: null,
        response: { clientDataJSON: buffer('c'), authenticatorData: buffer('a'), signature: buffer('s'), userHandle: buffer('u') },
      });
      vi.stubGlobal('PublicKeyCredential', function PublicKeyCredential() {});
      Object.defineProperty(navigator, 'credentials', { configurable: true, value: { get } });
    });

    it('signs in without email and password', async () => {
      window.history.replaceState(null, '', '/sign-in?returnUrl=%2Faccount');
      const sent: unknown[] = [];
      mockFetch({
        ...(await withPasskeys('localhost')),
        'POST /api/v1/auth/passkey/options': () => json(200, { ticket: 'ticket', options: { challenge: 'AQID', rpId: 'localhost' } }),
        'POST /api/v1/auth/passkey': (init) => {
          sent.push(JSON.parse(String(init?.body)));
          return sent.length === 1 ? json(401, { code: 'passkey_not_accepted' }) : json(200, user);
        },
      });
      const u = userEvent.setup();
      render(<AuthProvider><SignInPage /></AuthProvider>);
      const button = await screen.findByRole('button', { name: 'Sign in with a passkey' });
      get.mockRejectedValueOnce(new DOMException('', 'NotAllowedError'));
      await u.click(button);
      expect(await screen.findByRole('alert')).toHaveTextContent('No passkey was used.');
      await u.click(button);
      await vi.waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('This passkey was not accepted.'));
      await u.click(button);
      await vi.waitFor(() => expect(window.location.pathname).toBe('/account'));
      expect(sent[1]).toMatchObject({ ticket: 'ticket', rememberMe: false, credential: { rawId: 'aWQx', response: { signature: 'cw', userHandle: 'dQ' } } });
    });

    it('is not offered where the browser would refuse it', async () => {
      mockFetch(await withPasskeys('chat.example.org'));
      render(<AuthProvider><SignInPage /></AuthProvider>);
      await screen.findByLabelText('Email address');
      await vi.waitFor(() => expect(fetch).toHaveBeenCalled());
      expect(screen.queryByRole('button', { name: 'Sign in with a passkey' })).not.toBeInTheDocument();
    });

    it('leads back to the mobile app that opened the page', async () => {
      window.history.replaceState(null, '', '/sign-in/passkey?app=challenge');
      const sent: unknown[] = [];
      mockFetch({
        ...(await withPasskeys('localhost')),
        'POST /api/v1/auth/passkey/options': () => json(200, { ticket: 'ticket', options: { challenge: 'AQID', rpId: 'localhost' } }),
        'POST /api/v1/auth/passkey/app': (init) => {
          sent.push(JSON.parse(String(init?.body)));
          return json(200, { address: 'ruentis://signed-in?code=x' });
        },
      });
      const u = userEvent.setup();
      render(<AuthProvider><PasskeyForAppPage /></AuthProvider>);
      await vi.waitFor(() => expect(screen.getByRole('button', { name: 'Sign in with a passkey' })).toBeEnabled());
      await u.click(screen.getByRole('button', { name: 'Sign in with a passkey' }));
      expect(await screen.findByRole('link', { name: 'Open the app' })).toHaveAttribute('href', 'ruentis://signed-in?code=x');
      expect(sent[0]).toMatchObject({ app: 'challenge', ticket: 'ticket' });
    });
  });

  it('offers not to ask for a code on this device again, when the server allows it', async () => {
    const sent: unknown[] = [];
    const config = await base['GET /api/v1/auth/config']().json();
    mockFetch({
      ...base,
      'GET /api/v1/auth/config': () => json(200, { ...config, rememberedDeviceDays: 30 }),
      'POST /api/v1/auth/login': (init) => {
        const body = JSON.parse(String(init?.body));
        if (!body.code) return json(401, { code: 'two_step_required' });
        sent.push(body.rememberDevice);
        return json(200, user);
      },
    });
    const u = userEvent.setup();
    await signInWithPassword(u);
    await u.type(await screen.findByLabelText('6-digit code'), '123456');
    const remember = screen.getByRole('checkbox', { name: "Don't ask for a code on this device for 30 days" });
    expect(remember).not.toBeChecked();
    await u.click(remember);
    await u.click(screen.getByRole('button', { name: 'Sign in' }));
    await vi.waitFor(() => expect(sent).toEqual([true]));
  });

  it('goes back to the password when too many codes were wrong', async () => {
    mockFetch({
      ...base,
      'POST /api/v1/auth/login': (init) => json(401, { code: JSON.parse(String(init?.body)).code ? 'two_step_locked' : 'two_step_required' }),
    });
    const u = userEvent.setup();
    await signInWithPassword(u);
    await u.type(await screen.findByLabelText('6-digit code'), '000000{Enter}');
    expect(await screen.findByRole('alert')).toHaveTextContent('Too many wrong attempts.');
    expect(screen.getByLabelText('Password')).toHaveValue('');
  });

  it('offers to resend the confirmation link when the email is not confirmed', async () => {
    mockFetch({ ...base, 'POST /api/v1/auth/login': () => json(403, { code: 'email_not_confirmed' }) });
    const u = userEvent.setup();
    render(<AuthProvider><SignInPage /></AuthProvider>);

    await u.type(screen.getByLabelText('Email address'), 'ada@example.org');
    await u.type(screen.getByLabelText('Password'), 'correct horse battery');
    await u.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('link', { name: 'Send a new confirmation link' })).toHaveAttribute('href', '/resend-confirmation');
  });

  it('shows field-level validation errors from the API next to the field', async () => {
    window.history.replaceState(null, '', '/register');
    mockFetch({
      ...base,
      'POST /api/v1/auth/register': () => json(400, { code: 'validation_failed', errors: { password: ['password_too_short'] } }),
    });
    const u = userEvent.setup();
    render(<AuthProvider><RegisterPage /></AuthProvider>);

    await u.type(await screen.findByLabelText('Display name'), 'Ada');
    await u.type(screen.getByLabelText('Email address'), 'ada@example.org');
    await u.type(screen.getByLabelText('Password'), 'short');
    await u.click(screen.getByRole('button', { name: 'Create account' }));

    const password = screen.getByLabelText('Password');
    expect(await screen.findByText('The password is too short.')).toBeInTheDocument();
    expect(password).toHaveAttribute('aria-invalid', 'true');
  });

  it('leads back to the app when the app opened the page, and to the sign-in page otherwise', async () => {
    mockFetch(base);
    window.history.replaceState(null, '', '/forgot-password?app=1');
    const { unmount } = render(<AuthProvider><ForgotPasswordPage /></AuthProvider>);
    expect(screen.getByRole('link', { name: 'Back to the app' })).toHaveAttribute('href', 'ruentis://sign-in');
    unmount();

    window.history.replaceState(null, '', '/forgot-password');
    render(<AuthProvider><ForgotPasswordPage /></AuthProvider>);
    expect(screen.getByRole('link', { name: 'Back to sign in' })).toHaveAttribute('href', '/sign-in');
  });

  it('offers the external providers the server has, Apple included', async () => {
    mockFetch({ ...base, 'GET /api/v1/auth/config': () => json(200, { ...authConfig, externalProviders: ['google', 'apple'] }) });
    render(<AuthProvider><SignInPage /></AuthProvider>);
    expect(await screen.findByRole('link', { name: 'Continue with Apple' })).toHaveAttribute('href', '/api/v1/auth/external/apple?returnUrl=%2Faccount');
  });

  describe('confirming an email address', () => {
    beforeEach(() => window.history.replaceState(null, '', '/verify-email?user=u1&token=t1'));
    const refuse = (code: string) => json(400, { code: 'validation_failed', errors: { password: [code] } });

    it('needs only the link for an account without a password', async () => {
      mockFetch({ ...base, 'POST /api/v1/auth/confirm-email': () => new Response(null, { status: 204 }) });
      render(<AuthProvider><VerifyEmailPage /></AuthProvider>);
      expect(await screen.findByText(/Your email address is confirmed/)).toBeInTheDocument();
    });

    it('asks for the password of the account, and offers a new one to whoever does not know it', async () => {
      const sent: { password?: string }[] = [];
      mockFetch({
        ...base,
        'POST /api/v1/auth/confirm-email': (init) => {
          const body = JSON.parse(String(init?.body)) as { password?: string };
          sent.push(body);
          return !body.password ? refuse('password_required') : body.password === 'right one' ? new Response(null, { status: 204 }) : refuse('password_incorrect');
        },
      });
      const u = userEvent.setup();
      render(<AuthProvider><VerifyEmailPage /></AuthProvider>);

      await u.type(await screen.findByLabelText('Password'), 'wrong one');
      expect(screen.getByRole('link', { name: 'Choose a new password' })).toHaveAttribute('href', '/forgot-password');
      await u.click(screen.getByRole('button', { name: 'Confirm' }));
      expect(await screen.findByRole('alert')).toHaveTextContent('That is not the password of this account.');
      await u.type(screen.getByLabelText('Password'), 'right one');
      await u.click(screen.getByRole('button', { name: 'Confirm' }));
      expect(await screen.findByText(/Your email address is confirmed/)).toBeInTheDocument();
      expect(sent.map((s) => s.password)).toEqual([undefined, 'wrong one', 'right one']);
    });

    it('says so when the link no longer works', async () => {
      mockFetch({ ...base, 'POST /api/v1/auth/confirm-email': () => json(400, { code: 'invalid_or_expired_token' }) });
      render(<AuthProvider><VerifyEmailPage /></AuthProvider>);
      expect(await screen.findByRole('link', { name: 'Send a new confirmation link' })).toBeInTheDocument();
    });
  });

  describe('connecting the sign-in of an organization', () => {
    beforeEach(() => window.history.replaceState(null, '', '/connect-sign-in?ticket=a%2Bb'));

    it('is done only after the signed-in person agreed', async () => {
      const connected: string[] = [];
      mockFetch({
        ...base,
        'GET /api/v1/users/me': () => json(200, user),
        'GET /api/v1/auth/organization-sso/connect?ticket=a%2Bb': () => json(200, { organizationName: 'Acme' }),
        'POST /api/v1/auth/organization-sso/connect': (init) => {
          connected.push((JSON.parse(String(init?.body)) as { ticket: string }).ticket);
          return new Response(null, { status: 204 });
        },
      });
      const u = userEvent.setup();
      render(<AuthProvider><ConnectSignInPage /></AuthProvider>);

      expect(await screen.findByText(/the people who run the sign-in of “Acme” can open your account/)).toBeInTheDocument();
      expect(connected).toEqual([]);
      await u.click(screen.getByRole('button', { name: 'Connect' }));
      expect(await screen.findByText('Connected. From now on you can sign in through “Acme”.')).toBeInTheDocument();
      expect(connected).toEqual(['a+b']);
    });

    it('leads back to the app that opened the page', async () => {
      window.history.replaceState(null, '', '/connect-sign-in?ticket=a%2Bb&app=1');
      mockFetch({
        ...base,
        'GET /api/v1/users/me': () => json(200, user),
        'GET /api/v1/auth/organization-sso/connect?ticket=a%2Bb': () => json(200, { organizationName: 'Acme' }),
      });
      render(<AuthProvider><ConnectSignInPage /></AuthProvider>);
      expect(await screen.findByRole('link', { name: 'Back to the app' })).toHaveAttribute('href', 'ruentis://sign-in');
    });

    it('asks a signed-out person to sign in first and comes back', async () => {
      mockFetch(base);
      const Pages = () => (useLocation().pathname === '/connect-sign-in' ? <ConnectSignInPage /> : <SignInPage />);
      render(<AuthProvider><Pages /></AuthProvider>);
      await waitFor(() => expect(window.location.pathname).toBe('/sign-in'));
      expect(safeReturnUrl(new URLSearchParams(window.location.search).get('returnUrl'))).toBe('/connect-sign-in?ticket=a%2Bb');
    });

    it('explains a connection that belongs to someone else', async () => {
      mockFetch({
        ...base,
        'GET /api/v1/users/me': () => json(200, user),
        'GET /api/v1/auth/organization-sso/connect?ticket=a%2Bb': () => json(400, { code: 'organization_sso_connect_invalid' }),
      });
      render(<AuthProvider><ConnectSignInPage /></AuthProvider>);
      expect(await screen.findByRole('alert')).toHaveTextContent('You are signed in as ada@example.org');
      expect(screen.queryByRole('button', { name: 'Connect' })).not.toBeInTheDocument();
    });
  });

  it('accepts only same-app return paths', () => {
    expect(safeReturnUrl('/account')).toBe('/account');
    expect(safeReturnUrl('//evil.example')).toBe('/account');
    expect(safeReturnUrl('https://evil.example')).toBe('/account');
    expect(safeReturnUrl(null)).toBe('/account');
  });
});
