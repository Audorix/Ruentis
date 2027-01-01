import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { AppShell } from '../../app/AppShell';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { appLink } from './appLink';

describe('Getting the app (Phase 127)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(401, { code: 'unauthorized' }),
      'GET /health/ready': () => json(200, { status: 'healthy', checks: [] }),
    });
    window.history.replaceState(null, '', '/get-app');
  });

  afterEach(() => vi.unstubAllGlobals());

  it('keeps the address after the #, which browsers do not send', () => {
    const link = new URL(appLink('https://chat.example.com:8443', 'es'));
    expect(link.origin + link.pathname + link.search).toBe('https://ruentis.app/open/es');
    expect(link.hash).toBe('#server=https%3A%2F%2Fchat.example.com%3A8443');
  });

  it('shows a code and a link with the address of this server, also to those not signed in', async () => {
    render(<AuthProvider><AppShell /></AuthProvider>);
    expect(await screen.findByRole('heading', { level: 1, name: 'Ruentis on your phone' })).toBeInTheDocument();
    expect(screen.getByRole('img', { name: `QR code that opens the app with the address ${window.location.origin}` })).toHaveAttribute('src', expect.stringMatching(/^data:image\/svg\+xml,/));
    expect(screen.getByRole('link', { name: 'Open in the app' })).toHaveAttribute('href', appLink(window.location.origin, 'en'));
    // The tests run on http://, which the app from the stores refuses.
    expect(screen.getByRole('note')).toHaveTextContent('https://');
  });

  it('is offered on the sign-in page', async () => {
    window.history.replaceState(null, '', '/sign-in');
    render(<AuthProvider><AppShell /></AuthProvider>);
    expect(await screen.findByRole('link', { name: 'Get the app for your phone' })).toHaveAttribute('href', '/get-app');
  });

  it('speaks Spanish, and so does the page the link leads to', async () => {
    await i18n.changeLanguage('es');
    render(<AuthProvider><AppShell /></AuthProvider>);
    expect(await screen.findByRole('link', { name: 'Abrir en la aplicación' })).toHaveAttribute('href', appLink(window.location.origin, 'es'));
  });
});
