import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch, type Route } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { AdminPage } from './AdminPage';
import { providerEntries, stateOf } from './providers/providerState';

/** What the redesign of the administration (2026-12) added: unsaved changes, states, reviews and the menu. */

const permissions = ['settings.read', 'settings.manage', 'providers.read', 'providers.manage'];
const base: Record<string, Route> = {
  'GET /api/v1/auth/config': () => json(200, authConfig),
  'GET /api/v1/users/me': () => json(200, {
    id: 'u-admin', displayName: 'Admin', avatar: { initials: 'A' }, email: 'admin@example.org', emailConfirmed: true, hasPassword: true,
    externalProviders: [], roles: [], permissions, preferences: { uiLanguage: 'en' },
  }),
  'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
};
const setting = (key: string, group: string, kind: string, value: unknown, more = {}) =>
  ({ key, group, kind, value, source: 'default', locked: false, min: kind === 'integer' ? 0 : null, max: null, choices: null, ...more });
const settings = [
  setting('PrivateChats:Enabled', 'features', 'boolean', true),
  setting('Search:Enabled', 'features', 'boolean', true, { source: 'database' }),
  setting('Retention:MessageDays', 'retention', 'integer', 0),
  setting('Retention:DeletedMessageDays', 'retention', 'integer', 30),
];
const show = (address: string, routes: Record<string, Route>) => {
  window.history.replaceState(null, '', address);
  mockFetch({ ...base, ...routes });
  render(<AuthProvider><AdminPage /></AuthProvider>);
  return userEvent.setup();
};

describe('administration layout', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });
  afterEach(() => vi.restoreAllMocks());

  it('says what each way to notify phones sends where, and whether it works', async () => {
    let phones = { delivery: 'gateway', pushEnabled: true, ownPlatforms: [], gatewayUrl: 'https://push.test', serverId: 's-1', registeredAtUtc: '2027-01-04T10:00:00Z', lastSentAtUtc: null,
      problem: null as string | null, androidPhones: 3, iosPhones: 1, oldApps: 1 };
    const routes = {
      'GET /api/v1/admin/settings': () => json(200, [setting('Notifications:Phones', 'features', 'choice', 'gateway', { choices: ['gateway', 'own', 'off'] })]),
      'GET /api/v1/admin/notifications/phones': () => json(200, phones),
    };
    const user = show('/admin?tab=settings&group=features', routes);
    expect(await screen.findByText('Ready. Nothing sent yet.')).toBeInTheDocument();
    expect(screen.getByText(/never what it says or from whom/)).toBeInTheDocument();
    expect(screen.getByText(/3 Android, 1 iPhone\. 1 of them needs a newer app\./)).toBeInTheDocument();

    // Another choice is explained before it is saved; the state of the old one is not shown with it.
    await user.selectOptions(screen.getByRole('combobox', { name: 'Notifications on phones' }), 'own');
    expect(screen.getByText(/passes through Google and Apple/)).toBeInTheDocument();
    expect(screen.queryByText('Ready. Nothing sent yet.')).toBeNull();

    cleanup();
    phones = { ...phones, problem: 'server_blocked' };
    show('/admin?tab=settings&group=features', routes);
    expect(await screen.findByText(/Audorix has blocked this server/)).toBeInTheDocument();
  });

  it('keeps changes across the categories, asks before leaving, and can stay', async () => {
    const user = show('/admin?tab=settings&group=features', { 'GET /api/v1/admin/settings': () => json(200, settings) });
    await user.click(await screen.findByRole('switch', { name: 'Private chats' }));
    await user.click(screen.getByRole('link', { name: /^Data retention/ }));
    expect(window.location.search).toBe('?tab=settings&group=retention');
    expect(screen.getByText('1 unsaved change')).toBeInTheDocument();

    // Another page asks; "Keep editing" stays with the changes.
    await user.click(screen.getByRole('link', { name: 'Providers' }));
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Keep editing' }));
    expect(window.location.search).toBe('?tab=settings&group=retention');
    expect(screen.getByText('1 unsaved change')).toBeInTheDocument();

    // So does the browser's back button, and the address is put back meanwhile.
    window.history.replaceState(null, '', '/admin?tab=providers');
    window.dispatchEvent(new PopStateEvent('popstate'));
    expect(await screen.findByRole('alertdialog')).toBeInTheDocument();
    expect(window.location.search).toBe('?tab=settings&group=retention');
    await user.click(screen.getByRole('button', { name: 'Keep editing' }));

    // Going back to the saved value is no change: nothing asks any more.
    await user.click(screen.getByRole('link', { name: /^Features/ }));
    await user.click(screen.getByRole('switch', { name: 'Private chats' }));
    expect(screen.getByText('No unsaved changes')).toBeInTheDocument();
  });

  it('shows once more what happens to stored data before saving it', async () => {
    const saved: unknown[] = [];
    const user = show('/admin?tab=settings&group=retention', {
      'GET /api/v1/admin/settings': () => json(200, settings),
      'PUT /api/v1/admin/settings': (init) => {
        saved.push(JSON.parse(String(init?.body)));
        return json(200, settings);
      },
    });
    const days = await screen.findByLabelText(/^Deleted messages can be restored for/);
    await user.clear(days);
    await user.click(screen.getByRole('button', { name: 'Save changes' }));
    const review = await screen.findByRole('alertdialog', { name: 'Save changes to how long data is kept?' });
    expect(review).toHaveTextContent('30 days → 0 days (0 erases at once)');
    expect(saved).toEqual([]);
    await user.click(within(review).getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(saved).toEqual([{ values: { 'Retention:DeletedMessageDays': 0 } }]));
  });

  it('keeps the other changes when one setting is reset, and shows locks with the sources hidden', async () => {
    const user = show('/admin?tab=settings&group=features', {
      'GET /api/v1/admin/settings': () => json(200, [...settings, setting('Widgets:Enabled', 'features', 'boolean', true, { source: 'environment', locked: true })]),
      'PUT /api/v1/admin/settings': () => json(200, settings),
    });
    await user.click(await screen.findByRole('switch', { name: 'Private chats' }));
    await user.click(screen.getByRole('button', { name: 'Hide setting sources' }));
    expect(screen.getByText(/Set by the environment/)).toBeInTheDocument();
    expect(screen.getByRole('switch', { name: 'Website chat' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Reset to default' }));
    await waitFor(() => expect(screen.queryByText(/Set by the environment/)).not.toBeInTheDocument());
    expect(screen.getByText('1 unsaved change')).toBeInTheDocument();
    expect(screen.getByRole('switch', { name: 'Private chats' })).not.toBeChecked();
  });

  it('opens a provider from its address, filters, and asks before switching with unsaved values', async () => {
    const group = (name: string, key: string, value: string) => ({ name, restartRequired: false, fields: [{ key, kind: 'choice', value, hasValue: true, source: 'file', locked: false, choices: ['None', value] }] });
    const user = show('/admin?tab=providers&provider=captcha', {
      'GET /api/v1/admin/providers': () => json(200, [group('email', 'Email:Provider', 'Smtp'), group('captcha', 'Captcha:Provider', 'Turnstile')]),
      'GET /api/v1/admin/search': () => json(200, { provider: 'Database', enabled: true, pending: 0 }),
    });
    expect(await screen.findByRole('heading', { name: 'Human verification' })).toBeInTheDocument();
    const list = screen.getByRole('navigation', { name: 'Providers' });
    expect(within(list).getByRole('link', { name: /^Email/ })).toHaveTextContent('Not tested');
    await user.type(within(list).getByRole('searchbox'), 'smtp');
    expect(within(list).getAllByRole('link')).toHaveLength(1);
    await user.clear(within(list).getByRole('searchbox'));
    await user.click(screen.getByRole('button', { name: /^Failed/ }));
    expect(within(list).queryByRole('link')).not.toBeInTheDocument();
    await user.click(within(list).getByRole('button', { name: 'Clear filters' }));

    await user.selectOptions(within(screen.getByRole('region', { name: 'Human verification' })).getByRole('combobox'), 'None');
    await user.click(within(list).getByRole('link', { name: /^Email/ }));
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Discard changes' }));
    expect(await screen.findByRole('heading', { name: 'Email' })).toBeInTheDocument();
  });

  it('opens the menu as a drawer that Escape closes, with the focus back on its button', async () => {
    const user = show('/admin?tab=settings', { 'GET /api/v1/admin/settings': () => json(200, settings) });
    const button = await screen.findByRole('button', { name: 'Open the administration menu' });
    await user.click(button);
    expect(button).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('link', { name: 'Settings' })).toHaveFocus();
    await user.keyboard('{Escape}');
    expect(button).toHaveAttribute('aria-expanded', 'false');
    expect(button).toHaveFocus();
  });
});

describe('provider states', () => {
  const at = new Date();
  it('counts only a successful test of the saved values as operational', () => {
    const facts = { off: false, restartRequired: false };
    expect(stateOf({ ...facts, test: undefined })).toBe('notTested');
    expect(stateOf({ ...facts, test: { outcome: 'ok', at, unsaved: false } })).toBe('operational');
    expect(stateOf({ ...facts, test: { outcome: 'ok', at, unsaved: true } })).toBe('notTested');
    expect(stateOf({ ...facts, test: { outcome: 'valid', at, unsaved: false } })).toBe('notTested');
    expect(stateOf({ ...facts, test: { outcome: 'ai_key_rejected', at, unsaved: false } })).toBe('failed');
    expect(stateOf({ ...facts, restartRequired: true, test: undefined })).toBe('restartRequired');
    expect(stateOf({ ...facts, off: true, test: undefined })).toBe('notConfigured');
    expect(stateOf({ ...facts, off: true, protection: true, test: undefined })).toBe('warning');
  });

  it('shows the search index of a server that does not list search', () => {
    expect(providerEntries({ overview: null, groups: [], search: { provider: 'Database', enabled: true }, profiles: null, tests: {} }))
      .toEqual([{ key: 'search', implementation: 'Database', off: false, state: 'notTested' }]);
  });
});
