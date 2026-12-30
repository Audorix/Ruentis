import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AppShell } from '../../app/AppShell';
import i18n, { initI18n } from '../../i18n/i18n';
import { getJson, resetCsrfToken } from '../../shared/api/httpClient';
import type { OrganizationResponse, TwoStepRuleResponse } from '../../shared/api/contracts';
import { FakeHub } from '../../test/fakeHub';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AdminPage } from '../admin/AdminPage';
import { AuthProvider } from '../auth/AuthContext';
import { OrganizationTwoStepSection } from '../organizations/OrganizationTwoStepSection';
import { RealtimeProvider } from '../realtime/RealtimeContext';
import { TwoStepRuleNotice } from './TwoStepRule';

const rule = (change: Partial<TwoStepRuleResponse> = {}): TwoStepRuleResponse => ({
  action: 'setUp', from: '2027-01-15', appBlocked: true, administrationBlocked: false, forAdministrators: false,
  organizations: [{ id: 'o-1', name: 'Acme', from: '2027-01-15', due: true }], ...change,
});
const me = (twoStepRule: TwoStepRuleResponse | null, permissions: string[] = []) => ({
  id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' }, email: 'ana@example.org', emailConfirmed: true, hasPassword: true,
  externalProviders: [], roles: [], permissions, preferences: { uiLanguage: 'en' }, twoStepRule,
});
const base = {
  'GET /api/v1/auth/config': () => json(200, authConfig),
  'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
  'GET /api/v1/users/me/two-step': () => json(200, { available: true, enabled: false, recoveryCodesLeft: 0 }),
};

describe('two-step sign-in is required', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
    window.history.replaceState(null, '', '/nowhere');
  });

  const app = () => render(
    <AuthProvider>
      <RealtimeProvider factory={() => { throw new Error('no live connection while held back'); }}>
        <AppShell />
      </RealtimeProvider>
    </AuthProvider>,
  );

  it('shows only what to do, and opens the app after the recovery codes were saved', async () => {
    let done = false;
    mockFetch({
      ...base,
      'GET /api/v1/users/me': () => json(200, me(done ? rule({ action: 'signInAgain' }) : rule())),
      'POST /api/v1/users/me/two-step/setup': () => json(200, { key: 'ABCDEFGH', address: 'otpauth://totp/x?secret=ABCDEFGH', ticket: 'ticket' }),
      'POST /api/v1/users/me/two-step/enable': () => {
        done = true;
        return json(200, { codes: ['22222-BBBBB'] });
      },
    });
    const u = userEvent.setup();
    app();

    expect(await screen.findByRole('heading', { level: 1, name: 'Two-step sign-in is required' })).toBeInTheDocument();
    expect(screen.getByText('Acme requires two-step sign-in from its members.')).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
    await u.click(await screen.findByRole('button', { name: 'Turn on' }));
    await u.type(screen.getByLabelText('Current password'), 'right{Enter}');
    await u.type(await screen.findByLabelText('6-digit code'), '123456{Enter}');
    // The codes stay until the person saved them; only then the user is asked for again.
    expect(await screen.findByText('22222-BBBBB')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sign in again' })).not.toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'I saved them' }));
    expect(await screen.findByRole('button', { name: 'Sign in again' })).toBeInTheDocument();
  });

  it('lets the person leave the organization instead', async () => {
    let left = false;
    mockFetch({
      ...base,
      'GET /api/v1/users/me': () => json(200, me(rule(left ? { organizations: [{ id: 'o-2', name: 'Globex', from: '2027-01-15', due: true }] } : {}))),
      'DELETE /api/v1/organizations/o-1/members/u-ana': () => {
        left = true;
        return new Response(null, { status: 204 });
      },
    });
    const u = userEvent.setup();
    app();
    await u.click(await screen.findByRole('button', { name: 'Leave Acme instead' }));
    await u.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /Leave/ }));
    expect(await screen.findByText('Globex requires two-step sign-in from its members.')).toBeInTheDocument();
  });

  it('appears when the rule comes into force while the app is open', async () => {
    let due = false;
    mockFetch({
      ...base,
      'GET /api/v1/users/me': () => json(200, me(due ? rule() : null)),
      'GET /api/v1/organizations': () => json(200, []),
      'GET /api/v1/private-chats': () => json(200, []),
      'GET /api/v1/anything': () => json(403, { code: 'two_step_setup_required' }),
    });
    const hub = new FakeHub();
    render(<AuthProvider><RealtimeProvider factory={() => hub.asHub()}><AppShell /></RealtimeProvider></AuthProvider>);
    expect((await screen.findAllByRole('navigation')).length).toBeGreaterThan(0);
    due = true;
    await expect(getJson('/api/v1/anything')).rejects.toThrow();
    expect(await screen.findByRole('heading', { level: 1, name: 'Two-step sign-in is required' })).toBeInTheDocument();
  });

  it('holds back only the administration when it is the rule for administrators', async () => {
    mockFetch({ ...base, 'GET /api/v1/users/me': () => json(200, me(rule({ appBlocked: false, administrationBlocked: true, forAdministrators: true, organizations: [] }), ['users.read'])) });
    render(<AuthProvider><AdminPage /></AuthProvider>);
    expect(await screen.findByText('Administrators need two-step sign-in to open the administration.')).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Turn on' })).toBeInTheDocument();
  });

  it('tells before the day, and can be put off', async () => {
    const u = userEvent.setup();
    render(<TwoStepRuleNotice rule={rule({ appBlocked: false, organizations: [{ id: 'o-1', name: 'Acme', from: '2027-01-15', due: false }] })} />);
    expect(screen.getByText('From January 15, 2027, Acme requires two-step sign-in.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Set it up' })).toHaveAttribute('href', '/account?tab=security');
    await u.click(screen.getByRole('button', { name: 'Later' }));
    expect(screen.queryByText(/January/)).not.toBeInTheDocument();
  });

  it('is required by an organization from a day on, after its owner uses it', async () => {
    const organization = { id: 'o-1', name: 'Acme', myRole: 'owner', createdAtUtc: '2026-11-20T10:00:00Z', myPermissions: [], twoStepFrom: null, twoStepByProvider: true } satisfies OrganizationResponse;
    const member = (id: string, twoStep: 'on' | 'off' | 'provider') => ({ user: { id, displayName: id, avatar: { initials: 'X' } }, role: 'member' as const, joinedAtUtc: '2026-11-20T10:00:00Z', twoStep });
    const bodies: unknown[] = [];
    mockFetch({
      ...base,
      'PUT /api/v1/organizations/o-1/two-step': (init) => {
        bodies.push(JSON.parse(String(init?.body)));
        return bodies.length === 1 ? json(409, { code: 'two_step_yourself_first' }) : json(200, { ...organization, twoStepFrom: '2027-02-01', twoStepByProvider: false });
      },
    });
    const u = userEvent.setup();
    render(<OrganizationTwoStepSection organization={organization} members={[member('a', 'on'), member('b', 'off'), member('c', 'provider')]} onSaved={() => undefined} />);

    await u.click(screen.getByRole('switch', { name: 'Members must use two-step sign-in' }));
    expect(screen.getByText('1 member still has to set it up.')).toBeInTheDocument();
    await u.click(screen.getByRole('checkbox', { name: 'Signing in with another service is enough' }));
    expect(screen.getByText('2 members still have to set it up.')).toBeInTheDocument();
    const from = screen.getByLabelText('Required from');
    await u.clear(from);
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
    await u.type(from, '2027-02-01');
    await u.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/First turn on two-step sign-in for your own account/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Set it up' })).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(screen.getByText('Saved.')).toBeInTheDocument());
    expect(bodies).toEqual(Array(2).fill({ required: true, from: '2027-02-01', byProvider: false }));
  });
});
