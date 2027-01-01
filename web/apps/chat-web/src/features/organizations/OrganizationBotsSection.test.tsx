import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { AddBot } from '../bots/AddBot';
import { OrganizationBotsSection } from './OrganizationBotsSection';

const base = '/api/v1/organizations/o1/bots';
const csrf = {
  'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
  [`GET ${base}/places`]: () => json(200, { workspaces: [{ id: 'w1', name: 'Main' }], channels: [{ id: 'c1', name: 'help', workspace: 'Main' }] }),
};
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
    expect(sent).toEqual({ name: 'Helper', description: '', managersMayAdd: true, directChats: false, ai: null });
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
    const same = { description: 'Answers questions', managersMayAdd: true, paused: true, ai: null };
    expect(sent).toEqual([{ ...same, directChats: false }, { ...same, directChats: true }]);
  });

  it('makes an AI assistant that works only in chosen places, and keeps places the person cannot see', async () => {
    const ada = {
      ...bot, name: 'Ada',
      ai: { groups: false, support: true, knowledge: false, workspaces: [{ id: 'w1', name: 'Main' }], channels: [{ id: 'c9', name: null }] },
    };
    const sent: Record<string, unknown>[] = [];
    let all: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, all),
      [`POST ${base}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        all = [ada];
        return json(200, { id: 'b1', name: 'Ada', key: 'rtbot_secret' });
      },
      [`PUT ${base}/b1`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return json(200, ada);
      },
    });
    const user = userEvent.setup();
    render(<OrganizationBotsSection organizationId="o1" />);
    await user.type(await screen.findByLabelText('Name'), 'Ada');
    expect(screen.queryByText('Where it may work')).not.toBeInTheDocument();
    await user.click(screen.getByLabelText('An AI writes its messages'));
    await user.click(await screen.findByLabelText('All channels of Main'));
    await user.click(screen.getByLabelText('Support'));
    await user.click(screen.getByLabelText('It may read the approved knowledge'));
    await user.click(screen.getByRole('button', { name: 'Create bot' }));
    expect(await screen.findByText('May work in: Main, A channel you cannot see, support')).toBeInTheDocument();
    expect(screen.getByText('AI')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Change Ada' }));
    const form = within(screen.getByRole('form', { name: 'Change Ada' }));
    expect(form.queryByLabelText('An AI writes its messages')).not.toBeInTheDocument();
    expect(form.getByLabelText('A channel you cannot see')).toBeChecked();
    await user.click(form.getByLabelText(/#help/));
    await user.click(form.getByRole('button', { name: 'Save' }));
    await vi.waitFor(() => expect(sent).toHaveLength(2));
    expect(sent.map((s) => s.ai)).toEqual([
      { groups: false, support: true, knowledge: true, workspaceIds: ['w1'], channelIds: [] },
      { groups: false, support: true, knowledge: false, workspaceIds: ['w1'], channelIds: ['c9', 'c1'] },
    ]);
  });

  it('offers a manager only bots they may add and that are not in yet', async () => {
    const some = (id: string, name: string, ai = false) => ({ id, userId: `u-${id}`, name, description: `About ${name}`, directChats: false, mayAdd: true, ai });
    let sent: unknown;
    const added = vi.fn();
    mockFetch({
      ...csrf,
      'GET /api/v1/conversations/c1/bots/available': () => json(200, [some('1', 'Here'), some('2', 'Ada', true), some('3', 'Free')]),
      'POST /api/v1/conversations/c1/bots': (init) => {
        sent = JSON.parse(String(init?.body));
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<AddBot conversationId="c1" members={[{ id: 'u-1', displayName: 'Here', avatar: { initials: 'H' }, bot: true }]} onAdded={added} />);
    const choice = await screen.findByLabelText('Add a bot');
    expect(within(choice).getAllByRole('option').map((o) => o.textContent)).toEqual(['Choose a bot', 'Ada (AI)', 'Free']);
    await user.selectOptions(choice, 'Free');
    expect(screen.getByText('About Free')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Add bot' }));
    await vi.waitFor(() => expect(added).toHaveBeenCalled());
    expect(sent).toEqual({ botId: '3' });
  });
});
