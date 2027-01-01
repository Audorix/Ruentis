import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n, loadTextSections } from '../../i18n/i18n';
import type { ConversationEntryResponse, MeetingNotesResponse, UserSummary } from '../../shared/api/contracts';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { upsertEntry } from '../conversations/reactionsAndThreads';
import { MeetingNotes } from './MeetingNotes';

const url = '/api/v1/attachments/v1/notes';
const ana = { id: 'ana', displayName: 'Ana' } as UserSummary;
const none: MeetingNotesResponse = {
  state: 'none', error: null, nextAttemptAt: null, canCancel: false, canWrite: true, receiver: { provider: 'Anthropic', host: 'ai.example.org', local: false, shared: false },
  canEdit: true, revision: 0, summary: null, decisions: null, tasks: null, edited: null, shared: null,
};
const draft: MeetingNotesResponse = {
  ...none, state: 'done', canWrite: false, receiver: null, revision: 1,
  summary: [{ text: 'We open in Lisbon.', moments: [0.5, 64] }], decisions: [], tasks: [{ text: 'Book the room.', moments: [3], who: 'B' }],
};

function serve(routes: Parameters<typeof mockFetch>[0]) {
  mockFetch({ 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }), ...routes });
}

describe('Meeting notes (Phase 95)', () => {
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(async () => {
    resetCsrfToken();
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('asks before the transcript goes out, waits for the draft, and shares what a person corrected', async () => {
    let state: MeetingNotesResponse = none;
    const sent: unknown[] = [];
    const seek = vi.fn();
    serve({
      [`GET ${url}`]: () => json(200, state),
      [`POST ${url}`]: () => {
        state = { ...none, state: 'running', canCancel: true };
        return json(202, state);
      },
      [`PUT ${url}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        state = { ...draft, revision: 2, summary: [{ text: 'We open in Lisbon in May.', moments: [0.5, 64] }], shared: { by: ana, at: '2027-01-01T12:00:00Z' } };
        return json(200, state);
      },
    });
    const user = userEvent.setup();
    render(<MeetingNotes id="v1" shared={false} revision={null} look userId="ana" seek={seek} pollMs={20} />);
    await user.click(await screen.findByRole('button', { name: 'Write meeting notes' }));
    const dialog = screen.getByRole('alertdialog');
    expect(dialog).toHaveTextContent('sent to');
    expect(dialog).toHaveTextContent('ai.example.org');
    await user.click(within(dialog).getByRole('button', { name: 'Write meeting notes' }));
    expect(await screen.findByText('Writing the notes…')).toBeInTheDocument();
    state = draft;

    const notes = within(await screen.findByRole('region', { name: 'Meeting notes' }));
    expect(notes.getByText(/^Draft, written by AI/)).toBeInTheDocument();
    expect(notes.queryByText('Decisions')).not.toBeInTheDocument();
    await user.click(notes.getByRole('button', { name: 'Play from 1:04' }));
    expect(seek).toHaveBeenCalledWith({ start: 64 });

    await user.click(notes.getByRole('button', { name: 'Correct and share' }));
    const form = within(screen.getByRole('form', { name: 'Meeting notes' }));
    await user.type(form.getByLabelText('Summary 1'), '{Backspace} in May.');
    await user.click(form.getByRole('button', { name: 'Add an action item' }));
    await user.type(form.getByLabelText('Who does action item 2'), 'Carl');
    await user.type(form.getByLabelText('Action items 2'), 'Send the invitations');
    await user.click(form.getByRole('button', { name: 'Share with everybody here' }));
    expect(await screen.findByText(/Shared by Ana/)).toBeInTheDocument();
    expect(sent).toEqual([{
      revision: 1, share: true, decisions: [], summary: [{ text: 'We open in Lisbon in May.', moments: [0.5, 64] }],
      tasks: [{ text: 'Book the room.', moments: [3], who: 'B' }, { text: 'Send the invitations', moments: [], who: 'Carl' }],
    }]);
  });

  it('shows shared notes to everybody when they open them, and again after a change', async () => {
    let asked = 0;
    let state: MeetingNotesResponse = { ...draft, canEdit: false, canWrite: false, revision: 3, shared: { by: ana, at: '2027-01-01T12:00:00Z' } };
    serve({ [`GET ${url}`]: () => { asked++; return json(200, state); } });
    const user = userEvent.setup();
    const Notes = ({ shared = true, revision = 3 }) => <MeetingNotes id="v1" shared={shared} revision={revision} look={false} userId="ben" seek={undefined} />;
    const { rerender } = render(<Notes />);
    expect(asked).toBe(0);
    await user.click(screen.getByRole('button', { name: 'Show meeting notes' }));
    expect(await screen.findByText('We open in Lisbon.', { exact: false })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Edit notes' })).not.toBeInTheDocument();

    state = { ...state, revision: 4, summary: [{ text: 'We open in Porto.', moments: [] }] };
    rerender(<Notes revision={4} />);
    expect(await screen.findByText('We open in Porto.', { exact: false })).toBeInTheDocument();
    state = { ...none, canEdit: false, canWrite: false };
    rerender(<Notes shared={false} revision={5} />);
    expect(await screen.findByText('These notes are no longer shared.')).toBeInTheDocument();
    expect(screen.queryByText('We open in Porto.', { exact: false })).not.toBeInTheDocument();
  });

  it('keeps what was typed when somebody else was faster, and says why there are no notes', async () => {
    let state: MeetingNotesResponse = { ...none, state: 'failed', error: 'ai_provider_unavailable' };
    serve({ [`GET ${url}`]: () => json(200, state), [`PUT ${url}`]: () => json(409, { code: 'notes_changed' }) });
    const user = userEvent.setup();
    const { unmount } = render(<MeetingNotes id="v1" shared={false} revision={null} look userId="ana" seek={undefined} />);
    expect(await screen.findByRole('alert')).toHaveTextContent('No notes.');
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
    unmount();

    state = draft;
    render(<MeetingNotes id="v1" shared={false} revision={null} look userId="ana" seek={undefined} />);
    await user.click(await screen.findByRole('button', { name: 'Correct and share' }));
    await user.type(screen.getByLabelText('Summary 1'), ' Yes.');
    await user.click(screen.getByRole('button', { name: 'Save draft' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Somebody changed these notes in the meantime.');
    expect(screen.getByLabelText('Summary 1')).toHaveValue('We open in Lisbon. Yes.');
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Discard changes' }));
    await waitFor(() => expect(screen.getByText('We open in Lisbon.', { exact: false })).toBeInTheDocument());
  });

  it('reaches the message with a live update although its version stays', () => {
    const message = (notesRevision: number | null, hasNotes: boolean) =>
      ({ id: 'm1', sequence: 1, version: 1, attachments: [{ id: 'v1', transcriptRevision: 2, notesRevision, hasNotes }] }) as unknown as ConversationEntryResponse;
    const shared = upsertEntry([message(null, false)], message(3, true));
    expect(shared[0]!.attachments![0]!.hasNotes).toBe(true);
    expect(upsertEntry(shared, message(4, false))[0]!.attachments![0]!.hasNotes).toBe(false);
    expect(upsertEntry(shared, message(null, false))).toBe(shared);
  });
});
