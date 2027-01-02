import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import type { CaseTicketResponse } from '../../shared/api/contracts';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationTicketsSection } from '../organizations/OrganizationTicketsSection';
import { CaseTicket } from './CaseTicket';
import { TicketActions } from './TicketActions';

const user = { id: 'me' };
vi.mock('../auth/AuthContext', () => ({ useAuth: () => ({ user }) }));

const path = '/api/v1/support/conversations/c-1/ticket';
const system = '/api/v1/organizations/o-1/ticket-system';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const none: CaseTicketResponse = { available: true, canManage: true, provider: 'zendesk', ticket: null, canUpdate: false, update: null };
const linked: CaseTicketResponse = {
  ...none, available: false,
  ticket: { state: 'linked', number: '42', url: 'https://acme.zendesk.com/agent/tickets/42', status: 'hold', updated: true, checkedAtUtc: '2026-12-26T10:00:00Z', error: null, nextAttemptAtUtc: null, approvedBy: 'Ana', updateSentAtUtc: null },
};
const creating: CaseTicketResponse = {
  ...none, ticket: { state: 'creating', number: null, url: null, status: null, updated: true, checkedAtUtc: null, error: 'ticket_system_unavailable', nextAttemptAtUtc: '2026-12-26T10:00:00Z', approvedBy: 'Ana', updateSentAtUtc: null },
};

describe('Tickets (Phase 86)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('shows what is sent, keeps the text after an error and then shows the ticket', async () => {
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, none),
      [`GET ${path}/draft`]: () => json(200, { subject: 'Late', summary: 'Where is it?', fields: [{ name: 'source', value: 'Ruentis #1 · Ana' }, { name: 'priority', value: 'high' }] }),
      [`POST ${path}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return sent.length === 1 ? json(409, { code: 'ticket_rejected' }) : json(200, linked);
      },
    });
    const user = userEvent.setup();
    render(<CaseTicket conversationId="c-1" />);
    await user.click(await screen.findByRole('button', { name: 'Create ticket' }));
    const summary = await screen.findByLabelText('Summary');
    expect(summary).toHaveValue('Where is it?');
    expect(screen.getByText('Ruentis #1 · Ana')).toBeInTheDocument();
    expect(screen.getByText('High')).toBeInTheDocument();
    await user.clear(summary);
    await user.type(summary, 'Please check');
    const submit = () => user.click(screen.getAllByRole('button', { name: 'Create ticket' }).at(-1)!);
    await submit();
    expect(await screen.findByRole('alert')).toHaveTextContent('did not accept');
    expect(summary).toHaveValue('Please check');
    await submit();
    expect(await screen.findByRole('link', { name: 'Zendesk #42' })).toHaveAttribute('href', 'https://acme.zendesk.com/agent/tickets/42');
    expect(screen.getByText('On hold')).toBeInTheDocument();
    expect(sent[1]).toEqual({ subject: 'Late', category: '', summary: 'Please check' });
  });

  it('links by number, repeats an unanswered request and unlinks after a question', async () => {
    let state = none;
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, state),
      [`PUT ${path}`]: (init) => {
        expect(JSON.parse(String(init?.body))).toEqual({ reference: '42' });
        return json(200, (state = creating));
      },
      [`POST ${path}/retry`]: () => json(200, (state = linked)),
      [`DELETE ${path}`]: () => {
        state = { ...none, available: false };
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    const { container } = render(<CaseTicket conversationId="c-1" />);
    await user.click(await screen.findByRole('button', { name: 'Link ticket' }));
    await user.type(screen.getByLabelText('Ticket number or address'), '42{Enter}');
    expect(await screen.findByRole('status')).toHaveTextContent('tried again');
    await user.click(screen.getByRole('button', { name: 'Try again now' }));
    await screen.findByText('On hold');
    await user.click(screen.getByRole('button', { name: 'Unlink' }));
    await user.click(screen.getAllByRole('button', { name: 'Unlink' }).at(-1)!);
    await waitFor(() => expect(container).toBeEmptyDOMElement()); // No connection, no ticket.
  });

  it('lets AI draft a ticket and an update, which are sent only when approved (Phase 103)', async () => {
    localStorage.clear();
    const sent: [string, unknown][] = [];
    let state: CaseTicketResponse = none;
    const receiver = { provider: 'Anthropic', host: 'api.anthropic.com', local: false, shared: false };
    const keep = (name: string, next: () => Response) => (init?: RequestInit) => {
      sent.push([name, JSON.parse(String(init?.body ?? 'null'))]);
      return next();
    };
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, state),
      [`GET ${path}/draft`]: () => json(200, { subject: 'Late', summary: 'Where is it?', fields: [] }),
      'GET /api/v1/support/conversations/c-1/help': () => json(200, { reason: null, receiver, answers: false }),
      [`POST ${path}/suggestion`]: keep('suggest', () => json(200, state.ticket
        ? { subject: null, category: null, summary: 'The customer sent a photo.', partial: false }
        : { subject: 'Parcel late', category: 'Shipping', summary: 'Parcel 12 is late.', partial: false })),
      [`POST ${path}`]: keep('create', () => json(200, (state = { ...linked, available: true, canUpdate: true }))),
      [`POST ${path}/update`]: keep('update', () => json(200, (state = {
        ...state, canUpdate: false, update: { approvedBy: 'Ana', approvedAtUtc: '2027-01-02T10:00:00Z', error: 'ticket_system_unavailable', nextAttemptAtUtc: null },
      }))),
      [`POST ${path}/update/retry`]: keep('retry', () => json(200, (state = { ...state, canUpdate: true, update: null }))),
    });
    const user = userEvent.setup();
    render(<CaseTicket conversationId="c-1" />);
    await user.click(await screen.findByRole('button', { name: 'Create ticket' }));
    await user.type(await screen.findByLabelText('Summary'), '!');
    await user.click(await screen.findByRole('button', { name: 'Draft with AI' }));
    await user.click(screen.getByRole('button', { name: 'Replace' })); // Own words are not overwritten unasked.
    await user.click(screen.getByRole('button', { name: 'Continue' })); // Who receives the case.
    await waitFor(() => expect(screen.getByLabelText('Summary')).toHaveValue('Parcel 12 is late.'));
    expect(screen.getByLabelText('Category (optional)')).toHaveValue('Shipping');
    expect(screen.getByText(/Written by AI/)).toBeInTheDocument();
    expect(sent.map(([name]) => name)).toEqual(['suggest']);
    await user.type(screen.getByLabelText('Subject'), '!');
    await user.click(screen.getAllByRole('button', { name: 'Create ticket' }).at(-1)!);
    await user.click(await screen.findByRole('button', { name: 'Update ticket' }));
    await user.click(await screen.findByRole('button', { name: 'Draft with AI' }));
    await waitFor(() => expect(screen.getByLabelText('What is new')).toHaveValue('The customer sent a photo.'));
    await user.click(screen.getAllByRole('button', { name: 'Update ticket' }).at(-1)!);
    expect(await screen.findByRole('status')).toHaveTextContent('could not be sent: Zendesk did not answer.');
    expect(screen.getByText('approved by Ana')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Update ticket' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Try again now' }));
    await screen.findByRole('button', { name: 'Update ticket' });
    expect(sent.slice(1, 4)).toEqual([
      ['create', { subject: 'Parcel late!', category: 'Shipping', summary: 'Parcel 12 is late.' }], ['suggest', { language: 'en' }], ['update', { text: 'The customer sent a photo.' }]]);
  });

  it('lists what has not arrived yet, and nothing when there is nothing (Phase 103)', async () => {
    const waiting = { conversationId: 'c-7', caseNumber: 7, kind: 'create', approvedBy: 'Ben', approvedAtUtc: '2027-01-02T10:00:00Z', error: 'ticket_system_busy', nextAttemptAtUtc: '2027-01-02T10:05:00Z' };
    let list: unknown[] = [];
    mockFetch({ 'GET /api/v1/organizations/o-1/support/ticket-actions': () => json(200, list) });
    const opened: unknown[] = [];
    const first = render(<TicketActions organizationId="o-1" onOpen={() => undefined} />);
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(first.container).toBeEmptyDOMElement();
    first.unmount();
    list = [waiting, { ...waiting, kind: 'update', error: 'ticket_rejected', nextAttemptAtUtc: null }];
    const user = userEvent.setup();
    render(<TicketActions organizationId="o-1" onOpen={(...found) => opened.push(found)} />);
    await user.click(await screen.findByText('2 open ticket actions'));
    expect(screen.getByText(/Zendesk is busy or cannot be reached\. Next attempt/)).toBeInTheDocument();
    expect(screen.getByText(/No more automatic attempts/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Case #7 · Update ticket' }));
    expect(opened).toEqual([['c-7', 7]]);
    expect(document.querySelector('details')).not.toHaveAttribute('open');
  });

  it('saves the connection and asks for the secret again when the account changes', async () => {
    let body: unknown;
    const value = { provider: 'zendesk', account: 'acme', clientId: 'knock', fields: ['tags'], error: 'ticket_system_sign_in' };
    mockFetch({
      ...csrf,
      [`GET ${system}`]: () => json(200, value),
      [`PUT ${system}`]: (init) => {
        body = JSON.parse(String(init?.body));
        return json(200, { ...value, error: null, fields: ['priority', 'tags'] });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationTicketsSection organizationId="o-1" />);
    expect(await screen.findByRole('alert')).toHaveTextContent('sign-in');
    await user.click(screen.getByLabelText('Priority'));
    await user.click(screen.getByRole('button', { name: 'Check and save' }));
    await waitFor(() => expect(body).toEqual({ account: 'acme', clientId: 'knock', fields: ['tags', 'priority'] }));
    await waitFor(() => expect(screen.queryByText(/sign-in/)).not.toBeInTheDocument());
    await user.type(screen.getByLabelText('Zendesk address'), 'x');
    expect(screen.getByRole('button', { name: 'Check and save' })).toBeDisabled();
    expect(screen.getByLabelText('Client secret')).toBeRequired();
  });
});
