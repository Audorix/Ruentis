import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { KnowledgeTestsPanel } from './KnowledgeTestsPanel';

const base = '/api/v1/organizations/o1/knowledge/tests';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const empty = { questions: [], runs: [], reason: null, receiver: { provider: 'OpenAICompatible', host: 'ai.example.org', local: false, shared: false } };
const question = { id: 'q1', question: 'Returns?', expected: '30 days' };
const run = { id: 'r1', state: 'done', startedAtUtc: '2027-01-01T10:00:00Z', model: 'm-1', sources: 1, total: 2, asked: 2, right: 1, failed: 0, error: null };

describe('Test questions for approved knowledge (Phase 99)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => resetCsrfToken());

  it('asks the questions and shows how each went, and before', async () => {
    let state: object = empty;
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, state),
      [`POST ${base}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        state = { ...empty, questions: [question] };
        return json(200, state);
      },
      [`POST ${base}/runs`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        state = { ...empty, questions: [question], runs: [run] };
        return json(202, state);
      },
      [`GET ${base}/runs/r1`]: () =>
        json(200, [
          { question: 'Returns?', expected: '30 days', verdict: 'right', before: 'wrong', answer: 'You have 30 days.', reason: 'It says so.', error: null, erased: false },
          { question: 'Weather?', expected: null, verdict: 'unexpected', before: 'unexpected', answer: null, reason: null, error: null, erased: true },
        ]),
    });
    const user = userEvent.setup();
    render(<KnowledgeTestsPanel organizationId="o1" hasSources />);
    await user.type(await screen.findByLabelText('Test question'), 'Returns?');
    expect(screen.queryByRole('button', { name: 'Ask all questions' })).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('What the answer has to say'), '30 days');
    await user.click(screen.getByRole('button', { name: 'Add test question' }));
    expect(await screen.findByText('Expected: 30 days')).toBeInTheDocument();
    expect(screen.getByLabelText('Test question')).toHaveValue('');
    expect(screen.getByText(/sent to ai.example.org/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Ask all questions' }));
    expect(await screen.findByText('1 of 2 right')).toBeInTheDocument();
    const results = within(await waitFor(() => screen.getAllByRole('list').find((l) => l.tagName === 'OL')!));
    expect(results.getByText('(before: Wrong)')).toBeInTheDocument();
    expect(results.getByText('Answer: You have 30 days.')).toBeInTheDocument();
    expect(results.getByText(/one of its sources was withdrawn/)).toBeInTheDocument();
    expect(results.getAllByText(/before:/)).toHaveLength(1);
    expect(sent).toEqual([{ question: 'Returns?', expected: '30 days' }, { language: 'en' }]);
  });

  it('can be stopped, and says why it cannot be started', async () => {
    let state: object = { ...empty, questions: [question], runs: [{ ...run, state: 'running', asked: 1 }] };
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, state),
      [`POST ${base}/runs/r1/cancel`]: () => {
        state = { ...empty, reason: 'ai_limit_reached', questions: [question], runs: [{ ...run, state: 'stopped', asked: 1, error: 'ai_key_rejected' }] };
        return json(200, state);
      },
    });
    const user = userEvent.setup();
    render(<KnowledgeTestsPanel organizationId="o1" hasSources />);
    expect(await screen.findByRole('status')).toHaveTextContent('1 of 2 questions asked');
    await user.click(screen.getByRole('button', { name: 'Stop' }));
    expect(await screen.findByText(/stopped after 1 of 2/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ask all questions' })).toBeDisabled();
  });

  it('stays away until there is something to answer from', async () => {
    mockFetch({ [`GET ${base}`]: () => json(200, empty) });
    const { container } = render(<KnowledgeTestsPanel organizationId="o1" hasSources={false} />);
    await waitFor(() => expect(fetch).toHaveBeenCalled());
    expect(container).toBeEmptyDOMElement();
  });
});
