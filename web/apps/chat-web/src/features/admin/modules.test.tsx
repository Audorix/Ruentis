import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { AdminPage } from './AdminPage';
import { loader } from './modules';

const me = (permissions: string[]) => ({
  id: 'u-1', displayName: 'Ana', avatar: { initials: 'A' }, email: 'ana@example.org', emailConfirmed: true, hasPassword: true,
  externalProviders: [], roles: [], permissions, preferences: { uiLanguage: 'en' },
});
const page = { module: 'notes', name: 'overview', title: 'Notes', script: '/api/v1/module-files/notes/notes.js?v=1', style: '/api/v1/module-files/notes/notes.css?v=1' };
const routes = (permissions: string[]) => ({
  'GET /api/v1/auth/config': () => json(200, authConfig),
  'GET /api/v1/users/me': () => json(200, me(permissions)),
  'GET /api/v1/modules': () => json(200, { pages: [page], organizationPermissions: [] }),
});

describe('pages of modules', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });
  afterEach(() => vi.restoreAllMocks());

  it('shows the page to somebody who may open nothing else, and cleans up', async () => {
    window.history.replaceState(null, '', '/admin');
    mockFetch({ ...routes(['module.notes.overview']), 'GET /api/v1/modules/notes/count': () => json(200, { count: 3 }) });
    const clean = vi.fn();
    vi.spyOn(loader, 'load').mockResolvedValue({
      mount: (element, context) => {
        void context.get<{ count: number }>('/count').then((answer) => { element.textContent = `${context.language}: ${answer!.count}`; });
        return clean;
      },
    });
    const { unmount } = render(<AuthProvider><AdminPage /></AuthProvider>);

    expect(await screen.findByText('en: 3')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Notes' })).toHaveAttribute('aria-current', 'page');
    expect(document.querySelector('link[rel="stylesheet"][href*="notes.css"]')).not.toBeNull();
    unmount();
    expect(clean).toHaveBeenCalledOnce();
    expect(document.querySelector('link[href*="notes.css"]')).toBeNull();
  });

  it('keeps an error inside the page and can try again', async () => {
    window.history.replaceState(null, '', '/admin?tab=module&page=notes%2Foverview');
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    mockFetch(routes(['module.notes.overview']));
    const load = vi.spyOn(loader, 'load').mockRejectedValueOnce(new Error('not found')).mockResolvedValue({ mount: (element) => { element.textContent = 'Here it is'; } });
    render(<AuthProvider><AdminPage /></AuthProvider>);

    expect(await screen.findByText(/could not be shown/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('Here it is')).toBeInTheDocument();
    expect(load.mock.calls[1]![0]).not.toBe(load.mock.calls[0]![0]);
  });

  it('lists the installed modules in the overview, with what to do', async () => {
    window.history.replaceState(null, '', '/admin');
    mockFetch({
      ...routes(['installation.read']),
      'GET /api/v1/modules': () => json(200, { pages: [], organizationPermissions: [] }),
      'GET /api/v1/admin/overview': () => json(200, {
        version: '2.0.0', environment: 'Production', databaseProvider: 'Sqlite', storageProvider: 'Local', scanningEnabled: true, restartRequiredFor: [],
        users: 1, disabledUsers: 0, organizations: 1, registrationMode: 'open',
      }),
      'GET /api/v1/admin/recovery': () => json(503, {}),
      'GET /api/v1/admin/app-crashes': () => json(503, {}),
      'GET /api/v1/admin/modules': () => json(200, [
        { id: 'notes', name: 'Notes', version: '1.0.0', state: 'needs_database_update', problem: null },
        { id: 'old', name: 'Old one', version: '0.1', state: 'failed', problem: 'version' },
      ]),
    });
    render(<AuthProvider><AdminPage /></AuthProvider>);

    expect(await screen.findByText(/Run the migrate command/)).toBeInTheDocument();
    expect(screen.getByText(/made for another version/)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByText('Switched off')).toBeInTheDocument());
  });
});
