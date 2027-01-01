import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { CaseHelpBar, useCaseHelp } from './CaseHelp';

const user = vi.hoisted(() => ({ id: 'u-1' }));
vi.mock('../auth/AuthContext', () => ({ useAuth: () => ({ user }) }));

const path = '/api/v1/support/conversations/c-1/help';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const offered = { reason: null, receiver: { provider: 'OpenAICompatible', host: 'ai.example.org', local: false, shared: false } };

function Case({ onUse }: { onUse: (target: 'reply' | 'note', text: string) => void }) {
  const help = useCaseHelp('c-1');
  return <>{help.dialog}<CaseHelpBar help={help} onUse={onUse} /><p>Loaded</p></>;
}

describe('help from AI in a support case (Phase 97)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('asks once who may receive the case, and gives the draft only to the agent', async () => {
    const sent: unknown[] = [];
    const onUse = vi.fn();
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, offered),
      [`POST ${path}`]: (init) => {
        const body = JSON.parse(String(init?.body));
        sent.push(body);
        return sent.length === 3 ? json(409, { code: 'ai_limit_reached' }) : json(200, { text: `About ${body.kind}`, partial: body.kind === 'summary' });
      },
    });
    const person = userEvent.setup();
    render(<Case onUse={onUse} />);
    await person.click(await screen.findByRole('button', { name: 'Draft a reply' }));
    expect(screen.queryByRole('button', { name: 'Answer from approved knowledge' })).not.toBeInTheDocument(); // Nothing is approved.
    await person.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Cancel' }));
    expect(sent).toEqual([]);

    await person.click(screen.getByRole('button', { name: 'Draft a reply' }));
    expect(screen.getByRole('alertdialog')).toHaveTextContent('sent to ai.example.org');
    await person.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Continue' }));
    expect(await screen.findByText('About reply')).toBeInTheDocument();
    expect(screen.getByText(/without your internal notes/)).toBeInTheDocument();
    expect(onUse).not.toHaveBeenCalled();
    await person.click(screen.getByRole('button', { name: 'Put in the reply' }));
    expect(onUse).toHaveBeenLastCalledWith('reply', 'About reply');
    expect(screen.queryByText('About reply')).not.toBeInTheDocument();

    await person.click(screen.getByRole('button', { name: 'Summarize the case' }));
    expect(await screen.findByText('About summary')).toBeInTheDocument();
    expect(screen.getByText(/Only the newest part/)).toBeInTheDocument();
    await person.click(screen.getByRole('button', { name: 'Put in an internal note' }));
    expect(onUse).toHaveBeenLastCalledWith('note', 'About summary');

    await person.click(screen.getByRole('button', { name: 'Draft a handoff note' }));
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(onUse).toHaveBeenCalledTimes(2);
    expect(sent).toEqual(['reply', 'summary', 'handoff'].map((kind) => ({ kind, language: 'en' })));
  });

  it('shows what an answer is based on, or that there is none (Phase 99)', async () => {
    let found = true;
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, { ...offered, answers: true }),
      [`POST ${path}`]: () =>
        json(200, found
          ? { text: 'You have 30 days.\n\nhttps://help.example.org/returns', partial: false, missing: 'Whether it was used.', sources: [{ kind: 'page', title: 'Returns', link: 'https://help.example.org/returns', quote: 'within 30 days' }] }
          : { text: '', partial: false, missing: 'Lamps.', sources: [] }),
    });
    localStorage.setItem('ruentis.supportHelp.receiver.u-1', 'ai.example.org');
    const onUse = vi.fn();
    const person = userEvent.setup();
    render(<Case onUse={onUse} />);
    await person.click(await screen.findByRole('button', { name: 'Answer from approved knowledge' }));
    expect(await screen.findByText(/You have 30 days/)).toBeInTheDocument();
    expect(screen.getByText('Not in the approved knowledge: Whether it was used.')).toBeInTheDocument();
    await person.click(screen.getByText('1 source'));
    expect(screen.getByRole('link', { name: 'Returns' })).toHaveAttribute('href', 'https://help.example.org/returns');
    expect(screen.getByText('within 30 days')).toBeInTheDocument();
    await person.click(screen.getByRole('button', { name: 'Put in the reply' }));
    expect(onUse).toHaveBeenLastCalledWith('reply', 'You have 30 days.\n\nhttps://help.example.org/returns');

    found = false;
    await person.click(screen.getByRole('button', { name: 'Answer from approved knowledge' }));
    expect(await screen.findByText('No answer found in the approved knowledge.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Put in/ })).not.toBeInTheDocument();
    expect(onUse).toHaveBeenCalledTimes(1);
  });

  it('shows nothing where it is not allowed', async () => {
    mockFetch({ [`GET ${path}`]: () => json(200, { reason: 'ai_off', receiver: null }) });
    render(<Case onUse={vi.fn()} />);
    await vi.waitFor(() => expect(fetch).toHaveBeenCalled());
    expect(screen.queryByRole('region', { name: 'Help from AI' })).not.toBeInTheDocument();
  });
});
