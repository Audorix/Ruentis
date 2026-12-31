import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { AddBot } from '../bots/AddBot';
import { OrganizationBotsSection } from './OrganizationBotsSection';

const base = '/api/v1/organizations/o1/bots';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const bot = {
  id: 'b1', userId: 'u9', name: 'Helper', description: 'Answers questions', managersMayAdd: true, directChats: false, paused: false,
  keyEnding: 'ab12', rooms: 2, createdAtUtc: '2026-12-30T10:00:00Z', lastUsedAtUtc: null,
};

describe('bots', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => resetCsrfToken());

  it('creates a bot and shows its key once', async () => {
    let all: unknown[] = [];
    let sent: unknown;
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, all),
      [`POST ${base}`]: (init) => {
        sent = JSON.parse(String(init?.body));
        all = [bot];
        return json(200, { id: 'b1', name: 'Helper', key: 'rtbot_secret' });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationBotsSection organizationId="o1" />);
    expect(await screen.findByText('No bots yet.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Name'), 'Helper');
    await user.click(screen.getByLabelText('Managers of groups and channels may add it'));
    await user.click(screen.getByRole('button', { name: 'Create bot' }));
    expect(await screen.findByText('rtbot_secret')).toBeInTheDocument();
    expect(sent).toEqual({ name: 'Helper', description: '', managersMayAdd: true, directChats: false });
    expect(screen.getByText(/Key ends in ab12 · in 2 groups and channels · never used/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'I have saved it' }));
    expect(screen.queryByText('rtbot_secret')).not.toBeInTheDocument();
  });

  it('pauses, changes and withdraws a bot, and keeps the other settings', async () => {
    let current: typeof bot | null = bot;
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, current ? [current] : []),
      [`PUT ${base}/b1`]: (init) => {
        const change = JSON.parse(String(init?.body));
        sent.push(change);
        current = { ...bot, ...change };
        return json(200, current);
      },
      [`DELETE ${base}/b1`]: () => {
        current = null;
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationBotsSection organizationId="o1" />);
    await user.click(await screen.findByRole('button', { name: 'Pause Helper' }));
    expect(await screen.findByText('Paused')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Change Helper' }));
    const form = within(screen.getByRole('form', { name: 'Change Helper' }));
    await user.click(form.getByLabelText('Members may have a direct chat with it'));
    await user.click(form.getByRole('button', { name: 'Save' }));
    await user.click(await screen.findByRole('button', { name: 'Withdraw Helper' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Withdraw' }));
    expect(await screen.findByText('No bots yet.')).toBeInTheDocument();
    const same = { description: 'Answers questions', managersMayAdd: true, paused: true };
    expect(sent).toEqual([{ ...same, directChats: false }, { ...same, directChats: true }]);
  });

  it('offers a manager only bots they may add and that are not in yet', async () => {
    const some = (id: string, name: string, mayAdd: boolean) => ({ id, userId: `u-${id}`, name, description: `About ${name}`, directChats: false, mayAdd });
    let sent: unknown;
    const added = vi.fn();
    mockFetch({
      ...csrf,
      [`GET ${base}/available`]: () => json(200, [some('1', 'Here', true), some('2', 'Closed', false), some('3', 'Free', true)]),
      'POST /api/v1/conversations/c1/bots': (init) => {
        sent = JSON.parse(String(init?.body));
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<AddBot organizationId="o1" conversationId="c1" members={[{ id: 'u-1', displayName: 'Here', avatar: { initials: 'H' }, bot: true }]} onAdded={added} />);
    const choice = await screen.findByLabelText('Add a bot');
    expect(within(choice).getAllByRole('option').map((o) => o.textContent)).toEqual(['Choose a bot', 'Free']);
    await user.selectOptions(choice, 'Free');
    expect(screen.getByText('About Free')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Add bot' }));
    await vi.waitFor(() => expect(added).toHaveBeenCalled());
    expect(sent).toEqual({ botId: '3' });
  });
});
