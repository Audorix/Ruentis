import { Suspense } from 'react';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { FakeHub } from '../../test/fakeHub';
import { authConfig, json, mockFetch, type Route } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { ConversationView } from '../conversations/ConversationView';
import { NotificationsProvider, NotificationToasts } from '../notifications/NotificationsContext';
import { RealtimeProvider } from '../realtime/RealtimeContext';
import { ReportsPanel } from './reporting';

const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const carl = { id: 'u-carl', displayName: 'Carl', avatar: { initials: 'C' } };
const me = { ...ana, email: 'ana@example.org', emailConfirmed: true, preferences: { uiLanguage: 'en' }, hasPassword: true, externalProviders: [], roles: [], permissions: [] };
const none = () => new Response(null, { status: 204 });
const group = {
  id: 'c1', type: 'group', scope: 'organization', organizationId: 'o1', organizationName: 'Acme', title: 'Team', counterpart: null, myRole: 'member', muted: false,
  lastSequence: 2, lastReadSequence: 2, unreadCount: 0, lastActivityAtUtc: '2026-12-22T10:00:00Z',
};
const message = (id: string, sequence: number, actor: typeof ana, body: string, more = {}) => ({
  id, sequence, kind: 'message', actor, subject: null, text: null, body, createdAtUtc: '2026-12-22T09:01:00Z', version: 1, clientMessageId: id, ...more,
});

let blocked: (typeof ana)[];
let sent: unknown[];

const routes = (more: Record<string, Route> = {}): Record<string, Route> => ({
  'GET /api/v1/auth/config': () => json(200, authConfig),
  'GET /api/v1/users/me': () => json(200, me),
  'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
  'GET /api/v1/contacts/blocked': () => json(200, blocked.map((user) => ({ user, sinceUtc: '2026-12-22T09:00:00Z' }))),
  'GET /api/v1/reports/open': () => json(200, { installation: 0, organizations: [] }),
  'GET /api/v1/conversations': () => json(200, [group]),
  'GET /api/v1/conversations/c1': () => json(200, {
    conversation: group, description: null,
    participants: [ana, ben, carl].map((user) => ({ user, role: 'member', joinedAtUtc: '2026-12-22T09:00:00Z', lastDeliveredSequence: 3, lastReadSequence: 3 })),
  }),
  'GET /api/v1/conversations/c1/history': () => json(200, {
    items: [
      message('m1', 1, ben, 'You are useless'),
      message('m2', 2, carl, 'Lunch at noon', { replyTo: { id: 'm1', author: ben, excerpt: 'You are useless', deleted: false } }),
    ],
    nextCursor: null, hasMore: false,
  }),
  'POST /api/v1/conversations/c1/delivered': () => json(200, { lastDeliveredSequence: 3 }),
  'POST /api/v1/conversations/c1/read': () => json(200, { lastReadSequence: 3, unreadCount: 0 }),
  'POST /api/v1/reports': (init) => {
    sent.push(JSON.parse(String(init?.body)));
    return none();
  },
  'POST /api/v1/contacts/u-ben/block': () => {
    blocked = [ben];
    return none();
  },
  ...more,
});

const showChat = (hub: FakeHub) => render(
  <AuthProvider>
    <RealtimeProvider factory={() => hub.asHub()}>
      <NotificationsProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
        <NotificationToasts />
      </NotificationsProvider>
    </RealtimeProvider>
  </AuthProvider>,
);

describe('Block and report (Phase 131)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    blocked = [];
    sent = [];
    await i18n.changeLanguage('en');
  });

  it('hides the messages of a blocked person in a group until one is shown, and their toasts', async () => {
    blocked = [ben];
    const hub = new FakeHub();
    mockFetch(routes());
    showChat(hub);

    expect(await screen.findByText('Lunch at noon')).toBeInTheDocument();
    // His message and the quote of it are both hidden.
    await waitFor(() => expect(screen.getAllByText('Message from a person you blocked')).toHaveLength(2));
    expect(screen.queryByText(/You are useless/)).not.toBeInTheDocument();

    // Another chat: Ben's message brings no toast, Carl's does.
    hub.emit('MessageCreated', { eventId: 'x1', conversationId: 'c2', entry: message('x1', 5, ben, 'Answer me') });
    hub.emit('MessageCreated', { eventId: 'x2', conversationId: 'c2', entry: message('x2', 6, carl, 'Hello there') });
    expect(await screen.findByText('Hello there')).toBeInTheDocument();
    expect(screen.queryByText('Answer me')).not.toBeInTheDocument();

    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Show' }));
    expect(screen.getByText('You are useless')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Hide again' }));
    expect(screen.queryByText('You are useless')).not.toBeInTheDocument();
  });

  it('reports a message with a reason, says who sees it, and blocks its author on request', async () => {
    const hub = new FakeHub();
    mockFetch(routes());
    showChat(hub);
    const user = userEvent.setup();
    expect(await screen.findByText('Lunch at noon')).toBeInTheDocument();

    await user.click(screen.getAllByRole('button', { name: 'More' })[0]!);
    await user.click(screen.getByRole('menuitem', { name: 'Report' }));
    const dialog = await screen.findByRole('dialog', { name: 'Report message' });
    expect(within(dialog).getByText(/The owners and administrators of Acme review it\..*Ben is not told\./)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Send report' })).toBeDisabled();
    await user.click(within(dialog).getByLabelText('Harassment or insults'));
    await user.type(within(dialog).getByLabelText('Comment (optional)'), 'Again');
    await user.click(within(dialog).getByLabelText('Also block Ben'));
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }));

    expect(await within(dialog).findByText('Thank you. The report was sent and Ben is blocked.')).toBeInTheDocument();
    expect(sent).toEqual([{ conversationId: 'c1', messageId: 'm1', userId: 'u-ben', reason: 'harassment', comment: 'Again' }]);
    await user.click(within(dialog).getByRole('button', { name: 'Done' }));
    // At once, without waiting for a live event.
    await waitFor(() => expect(screen.queryByText('You are useless')).not.toBeInTheDocument());
  });

  it('lets a reviewer delete the reported message after confirming, and close the report with a note', async () => {
    const report = {
      id: 'r1', reason: 'harassment', comment: 'Again', createdAtUtc: '2026-12-22T09:05:00Z', reporter: ana, reported: ben, organizationId: 'o1', organizationName: 'Acme',
      conversationTitle: 'Team', message: { body: 'You are useless', files: ['insult.png'], sentAtUtc: '2026-12-22T09:01:00Z' },
      canDeleteMessage: true, canRemoveMember: false, canDisableAccount: false, messageDeleted: false, memberRemoved: false, accountDisabled: false, closedAtUtc: null, closedBy: null, closeNote: null as string | null,
    };
    let current = report;
    let open = true;
    const calls: string[] = [];
    mockFetch(routes({
      'GET /api/v1/organizations/o1/reports?state=open&skip=0&take=20': () => json(200, { items: open ? [current] : [], total: open ? 1 : 0, open: open ? 1 : 0 }),
      'POST /api/v1/organizations/o1/reports/r1/delete-message': () => {
        calls.push('delete');
        current = { ...report, canDeleteMessage: false, messageDeleted: true };
        return json(200, current);
      },
      'POST /api/v1/organizations/o1/reports/r1/close': (init) => {
        calls.push(`close ${String(init?.body)}`);
        open = false;
        return json(200, current);
      },
    }));
    const user = userEvent.setup();
    render(<AuthProvider><RealtimeProvider factory={() => new FakeHub().asHub()}><ReportsPanelInPage /></RealtimeProvider></AuthProvider>);

    expect(await screen.findByText('Reported: Ben')).toBeInTheDocument();
    expect(screen.getByText('You are useless')).toBeInTheDocument();
    expect(screen.getByText('Files: insult.png')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Remove from organization' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Delete message' }));
    let dialog = await screen.findByRole('alertdialog', { name: 'Delete this message?' });
    expect(calls).toEqual([]);
    await user.click(within(dialog).getByRole('button', { name: 'Delete message' }));
    expect(await screen.findByText('Message deleted')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Close report' }));
    dialog = await screen.findByRole('alertdialog', { name: 'Close this report?' });
    await user.type(within(dialog).getByLabelText('Note for other reviewers (optional)'), 'Warned');
    await user.click(within(dialog).getByRole('button', { name: 'Close report' }));
    expect(await screen.findByText('No open reports.')).toBeInTheDocument();
    expect(calls).toEqual(['delete', 'close {"note":"Warned"}']);
  });
});

function ReportsPanelInPage() {
  return <Suspense fallback={null}><ReportsPanel organizationId="o1" /></Suspense>;
}
