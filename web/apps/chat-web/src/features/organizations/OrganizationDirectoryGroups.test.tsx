import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n, loadTextSections } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationDirectoryGroups } from './OrganizationDirectoryGroups';
import type { DirectoryGroupRule } from './organizationsApi';

const path = '/api/v1/organizations/o-1/directory/groups';
const nothing: DirectoryGroupRule = { administrator: false, accessGroupId: null, workspaces: [] };

describe('Groups of the directory', () => {
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('shows whom a change concerns before it can be saved', async () => {
    let gives = nothing;
    const sent: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, { groups: [{ id: 'g-1', name: 'Sales', people: 2, gives }], accessGroups: [{ id: 'a-1', name: 'Sellers' }], workspaces: [{ id: 'w-1', name: 'Office' }] }),
      [`POST ${path}/g-1/preview`]: () => json(200, {
        version: 'v1', people: 2, given: 1, taken: 1,
        changes: [{ person: 'Ada', access: 'workspace', name: 'Office', give: true }, { person: 'Grace', access: 'administrator', name: null, give: false }],
      }),
      [`PUT ${path}/g-1`]: (init) => {
        const body = JSON.parse(String(init?.body)) as { gives: DirectoryGroupRule };
        sent.push(body);
        gives = body.gives;
        return json(200, { id: 'g-1', name: 'Sales', people: 2, gives });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationDirectoryGroups organizationId="o-1" />);
    expect(await screen.findByText('Gives nothing yet')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Choose what “Sales” gives' }));
    await user.selectOptions(screen.getByLabelText('Workspace “Office”'), 'member');
    expect(screen.queryByRole('button', { name: 'Save and apply' })).toBeNull();
    await user.dblClick(screen.getByRole('button', { name: 'Show what changes' })); // Must not save.
    const preview = await screen.findByRole('status');
    expect(within(preview).getAllByRole('listitem').map((l) => l.textContent)).toEqual([
      'Ada gets: member of the workspace “Office”', 'Grace loses: administrator of the organization']);

    expect(preview).toHaveTextContent('1 right is given. 1 right is taken away.');
    expect(sent).toEqual([]);

    // Another choice needs another look.
    await user.click(screen.getByLabelText('Administrator of the organization'));
    expect(screen.queryByRole('button', { name: 'Save and apply' })).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Show what changes' }));
    await user.click(await screen.findByRole('button', { name: 'Save and apply' }));
    expect(await screen.findByText('Administrator of the organization · Workspace “Office”')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Choose what “Sales” gives' })).toHaveFocus();
    expect(sent).toEqual([{ version: 'v1', gives: { administrator: true, accessGroupId: null, workspaces: [{ workspaceId: 'w-1', administrator: false }] } }]);
  });

  it('asks to look again when something changed meanwhile', async () => {
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, { groups: [{ id: 'g-1', name: 'Sales', people: 0, gives: nothing }], accessGroups: [], workspaces: [] }),
      [`POST ${path}/g-1/preview`]: () => json(200, { version: 'v1', people: 0, given: 0, taken: 0, changes: [] }),
      [`PUT ${path}/g-1`]: () => json(409, { code: 'directory_preview_outdated' }),
    });
    const user = userEvent.setup();
    render(<OrganizationDirectoryGroups organizationId="o-1" />);
    await user.click(await screen.findByRole('button', { name: 'Choose what “Sales” gives' }));
    await user.click(screen.getByRole('button', { name: 'Show what changes' }));
    expect(await screen.findByText('Nothing changes for anyone now.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save and apply' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Look at the changes again');
    expect(screen.getByRole('button', { name: 'Show what changes' })).toBeEnabled();
  });
});
