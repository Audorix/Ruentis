import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { SupportTopics } from './SupportTopics';

const base = '/api/v1/organizations/o1/support/report';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const receiver = { provider: 'OpenAICompatible', host: 'ai.example.org', local: false, shared: false };
const report = {
  state: 'done', days: 30, startedAtUtc: '2027-01-01T10:00:00Z', model: 'm', total: 9, sorted: 9, partial: false, cases: 6, before: 3, other: 1, error: null,
  topics: [
    { topic: 'late delivery', about: 'They wait for a parcel.', cases: 4, before: 1, untagged: 2, newest: [{ conversationId: 'c1', caseNumber: 12, subject: 'Parcel' }] },
    { topic: 'password', about: null, cases: 1, before: 0, untagged: 0, newest: [] },
    { topic: 'refund', about: null, cases: 0, before: 2, untagged: 0, newest: [] },
  ],
};

describe('Topics of support cases (Phase 100)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  beforeEach(() => resetCsrfToken());

  it('finds topics when asked, opens a case and makes a topic a tag', async () => {
    let state: object = { report: null, reason: null, receiver, canTag: true };
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${base}`]: () => json(200, state),
      [`POST ${base}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        state = { ...state, report };
        return json(202, state);
      },
      [`POST ${base}/tags`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return json(200, { cases: 2 });
      },
      [`DELETE ${base}`]: () => {
        state = { ...state, report: null };
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    const opened: unknown[] = [];
    render(<SupportTopics organizationId="o1" onOpen={(...found) => opened.push(found)} />);
    await user.click(await screen.findByText('Topics'));
    expect(screen.getByText(/to ai.example.org, without internal notes/)).toBeInTheDocument();
    expect(sent).toEqual([]);
    await user.selectOptions(screen.getByLabelText('Period'), '7');
    await user.click(screen.getByRole('button', { name: 'Find topics' }));
    expect(await screen.findByText('3 more than before')).toBeInTheDocument();
    expect(screen.getByText('They wait for a parcel.')).toBeInTheDocument();
    expect(screen.getByText('new')).toBeInTheDocument();
    expect(screen.getByText('none any more')).toBeInTheDocument();
    expect(screen.getByText('1 case without a topic')).toBeInTheDocument();
    await user.click(screen.getByText('Newest cases'));
    await user.click(screen.getByRole('button', { name: 'Case #12 · Parcel' }));
    expect(opened).toEqual([['c1', 12]]);
    await user.click(screen.getByText('Topics')); // It closed, so that it does not cover the case.
    await user.click(screen.getByRole('button', { name: 'Add as a tag to 2 cases' }));
    expect(await screen.findByText('Tag added to 2 cases.')).toBeInTheDocument();
    expect(sent).toEqual([{ days: 7, language: 'en' }, { topic: 'late delivery' }]);
    await user.click(screen.getByRole('button', { name: 'Delete report' }));
    await waitFor(() => expect(screen.queryByText('late delivery')).not.toBeInTheDocument());
  });

  it('shows how far it is, and why it stopped', async () => {
    let state: object = { report: { ...report, state: 'running', sorted: 5, topics: [] }, reason: null, receiver, canTag: false };
    mockFetch({ [`GET ${base}`]: () => json(200, state) });
    const user = userEvent.setup();
    const { unmount } = render(<SupportTopics organizationId="o1" onOpen={() => undefined} />);
    await user.click(await screen.findByText('Topics'));
    expect(await screen.findByRole('status')).toHaveTextContent('5 of 9 cases sorted');
    unmount();
    state = { report: { ...report, state: 'stopped', error: 'ai_key_rejected', before: null, partial: true }, reason: 'ai_off', receiver: null, canTag: false };
    render(<SupportTopics organizationId="o1" onOpen={() => undefined} />);
    await user.click(await screen.findByText('Topics'));
    expect(await screen.findByText(/The report was not finished/)).toBeInTheDocument();
    expect(screen.getByText(/Only the newest 500 cases/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Find topics|Add as a tag/ })).not.toBeInTheDocument();
  });

  it('is not there when the owners have not allowed it', async () => {
    mockFetch({ [`GET ${base}`]: () => json(200, { report: null, reason: 'ai_off', receiver: null, canTag: true }) });
    const { container } = render(<SupportTopics organizationId="o1" onOpen={() => undefined} />);
    await waitFor(() => expect(fetch).toHaveBeenCalled());
    expect(container).toBeEmptyDOMElement();
  });
});
