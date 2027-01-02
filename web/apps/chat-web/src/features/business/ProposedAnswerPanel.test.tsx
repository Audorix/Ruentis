import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { ProposedAnswerPanel } from './ProposedAnswerPanel';

const base = '/api/v1/support/conversations/c1/proposal';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const answer = {
  id: 'p1', text: 'Three days.', missing: null, createdAtUtc: '2027-01-01T10:00:00Z',
  sources: [{ kind: 'text', title: 'Delivery', link: null, quote: 'Parcels arrive within three days.' }],
};

describe('Answers the website AI assistant proposes (Phase 101)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => resetCsrfToken());

  it('goes to the customer only when somebody sends it, in their words', async () => {
    let current: object | null = answer;
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, { proposes: true, answer: current }),
      [`POST ${base}/p1/approve`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        current = null;
        return new Response(null, { status: 204 });
      },
    });
    const onSent = vi.fn();
    const user = userEvent.setup();
    render(<ProposedAnswerPanel conversationId="c1" onSent={onSent} />);
    const text = await screen.findByLabelText('Answer to the customer');
    expect(text).toHaveValue('Three days.');
    expect(screen.getByText(/Written by AI. Read it before you send it/)).toBeInTheDocument();
    expect(screen.getByText('Parcels arrive within three days.')).toBeInTheDocument();
    expect(sent).toEqual([]);
    await user.clear(text);
    expect(screen.getByRole('button', { name: 'Send as the assistant' })).toBeDisabled();
    await user.type(text, 'About three days.');
    await user.click(screen.getByRole('button', { name: 'Send as the assistant' }));
    await waitFor(() => expect(onSent).toHaveBeenCalledOnce());
    expect(sent).toEqual([{ text: 'About three days.' }]);
    await waitFor(() => expect(screen.queryByLabelText('Answer to the customer')).not.toBeInTheDocument());
  });

  it('says when a colleague was faster', async () => {
    let current: object | null = answer;
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, { proposes: true, answer: current }),
      [`POST ${base}/p1/approve`]: () => {
        current = null;
        return json(409, { code: 'website_agent_answer_gone' });
      },
    });
    const onSent = vi.fn();
    const user = userEvent.setup();
    render(<ProposedAnswerPanel conversationId="c1" onSent={onSent} />);
    await user.click(await screen.findByRole('button', { name: 'Send as the assistant' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('This answer is no longer there.');
    expect(onSent).not.toHaveBeenCalled();
  });

  it('has nothing to send when the knowledge has no answer, and can be discarded', async () => {
    let current: object | null = { ...answer, text: null, missing: 'the price of express', sources: [] };
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, { proposes: true, answer: current }),
      [`DELETE ${base}/p1`]: () => {
        current = null;
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    const { container } = render(<ProposedAnswerPanel conversationId="c1" onSent={vi.fn()} />);
    expect(await screen.findByText(/found no answer in the approved knowledge/)).toBeInTheDocument();
    expect(screen.getByText(/the price of express/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Send as the assistant' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Discard' }));
    await waitFor(() => expect(container).toBeEmptyDOMElement());
  });
});
