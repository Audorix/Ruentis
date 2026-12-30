import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n, loadTextSections } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationDirectorySection } from './OrganizationDirectorySection';
import type { OrganizationDirectory } from './organizationsApi';

const path = '/api/v1/organizations/o-1/directory';
const none: OrganizationDirectory = {
  connected: false, address: 'https://chat.example/api/scim/v2', tokenEnding: null, connectedAtUtc: null, lastUsedAtUtc: null,
  people: 0, hasVerifiedDomain: true, canCreateAccounts: true,
};
const connected = { ...none, connected: true, tokenEnding: 'wxyz', connectedAtUtc: '2026-12-30T10:00:00Z' };

describe('Directory of an organization', () => {
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('shows the address and the token once, and disconnects after a question', async () => {
    let state: OrganizationDirectory = none;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, state),
      [`POST ${path}/token`]: () => json(200, { directory: (state = connected), token: 'ktdr_secret-wxyz' }),
      [`GET ${path}/groups`]: () => json(200, { groups: [], accessGroups: [], workspaces: [] }),
      [`DELETE ${path}`]: () => { state = none; return new Response(null, { status: 204 }); },
    });
    const user = userEvent.setup();
    const { unmount } = render(<OrganizationDirectorySection organizationId="o-1" />);
    await user.click(await screen.findByRole('button', { name: 'Connect a directory' }));
    expect(await screen.findByLabelText('Secret token')).toHaveValue('ktdr_secret-wxyz');
    expect(screen.getByLabelText('Address for the directory')).toHaveValue('https://chat.example/api/scim/v2');
    expect(screen.getByText('0 members come from the directory. It has not been in touch yet.')).toBeInTheDocument();
    unmount();

    render(<OrganizationDirectorySection organizationId="o-1" />);
    expect(await screen.findByText('The token ends in wxyz.')).toBeInTheDocument();
    expect(screen.queryByLabelText('Secret token')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Disconnect' }));
    const dialog = await screen.findByRole('alertdialog');
    expect(dialog).toHaveTextContent('Members keep everything they have');
    await user.click(Array.from(dialog.querySelectorAll('button')).find((b) => b.textContent === 'Disconnect')!);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Connect a directory' })).toBeEnabled());
  });

  it('asks for a verified domain first', async () => {
    mockFetch({ [`GET ${path}`]: () => json(200, { ...none, hasVerifiedDomain: false, canCreateAccounts: false }) });
    render(<OrganizationDirectorySection organizationId="o-1" />);
    expect(await screen.findByRole('button', { name: 'Connect a directory' })).toBeDisabled();
    expect(screen.getByText(/Verify a company domain above first/)).toBeInTheDocument();
    expect(screen.getByText(/Registration is closed/)).toBeInTheDocument();
  });
});
