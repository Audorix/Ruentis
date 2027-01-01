import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationModuleAiSections } from './OrganizationAiSection';

const url = (capability: string) => `/api/v1/organizations/o1/ai/${capability}`;
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const off = (capability: string, usedBy: { name: string; purpose: string }[] | null) => ({
  capability, source: 'off', canChange: true, provider: null, endpoint: null, model: null, hasKey: false, monthlyTokenLimit: null, monthlyMinuteLimit: null,
  receiver: null, offered: null, error: null, usage: [{ month: '2026-12', inputTokens: 0, outputTokens: 0, requests: 0 }], usedBy,
});
const on = (capability: string, usedBy: { name: string; purpose: string }[] | null) => ({
  ...off(capability, usedBy), source: 'own', provider: 'OpenAICompatible', endpoint: 'https://ai.example.org/v1', model: 'small', hasKey: true, monthlyTokenLimit: 5000,
  receiver: { provider: 'OpenAICompatible', host: 'ai.example.org', local: false, shared: false },
});
const notes = [{ name: 'Notes', purpose: 'Finds notes by their meaning.' }];

describe('AI for meeting notes and optional modules (Phases 95 and 175)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('mentions the search only when a module uses it, and assistants always, for meeting notes', async () => {
    const seen = vi.fn();
    mockFetch({
      [`GET ${url('assistants')}`]: () => { seen(); return json(200, off('assistants', null)); },
      [`GET ${url('embeddings')}`]: () => { seen(); return json(200, off('embeddings', null)); },
    });
    render(<OrganizationModuleAiSections organizationId="o1" />);
    await waitFor(() => expect(seen).toHaveBeenCalledTimes(2));
    expect(await screen.findByRole('region', { name: 'AI assistants' })).toBeInTheDocument();
    expect(screen.getAllByRole('region')).toHaveLength(1);
    expect(screen.queryByRole('button', { name: 'Allow meeting notes' })).not.toBeInTheDocument(); // Only with a provider.
  });

  it('says which module uses it, offers no Claude for the search, and can be switched off without a module', async () => {
    const sent: unknown[] = [];
    let current: unknown = off('embeddings', notes);
    mockFetch({
      ...csrf,
      [`GET ${url('assistants')}`]: () => json(200, on('assistants', null)),
      [`PUT ${url('assistants')}/meeting-notes`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return json(200, { ...on('assistants', null), meetingNotes: true });
      },
      [`GET ${url('embeddings')}`]: () => json(200, current),
      [`PUT ${url('embeddings')}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        current = on('embeddings', notes);
        return json(200, current);
      },
    });
    render(<OrganizationModuleAiSections organizationId="o1" />);

    const search = within(await screen.findByRole('region', { name: 'Search by meaning' }));
    expect(search.getByText('Finds notes by their meaning.', { exact: false })).toHaveTextContent('Notes: Finds notes by their meaning.');
    expect(search.queryByLabelText('Service')).not.toBeInTheDocument();
    await userEvent.type(search.getByLabelText('Address (API base URL)'), 'https://ai.example.org/v1');
    await userEvent.type(search.getByLabelText('Model'), 'small');
    await userEvent.click(search.getByRole('button', { name: 'Switch on' }));
    expect(await search.findByText('On: texts of the modules are sent to ai.example.org.')).toBeInTheDocument();
    expect(sent).toEqual([{ source: 'own', provider: 'OpenAICompatible', endpoint: 'https://ai.example.org/v1', model: 'small', monthlyTokenLimit: 1000000 }]);

    const assistants = within(await screen.findByRole('region', { name: 'AI assistants' }));
    expect(assistants.getByRole('button', { name: 'Switch off' })).toBeInTheDocument();

    // Meeting notes are a decision of their own, and the owner reads first what it means.
    await userEvent.click(assistants.getByRole('button', { name: 'Allow meeting notes' }));
    const dialog = within(screen.getByRole('alertdialog'));
    expect(dialog.getByText(/whole transcript of the meeting is sent/)).toBeInTheDocument();
    await userEvent.click(dialog.getByRole('button', { name: 'Allow meeting notes' }));
    expect(await assistants.findByText('On: people can have meeting notes written.')).toBeInTheDocument();
    expect(sent[1]).toEqual({ allowed: true });
  });
});
