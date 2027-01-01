import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n, loadTextSections } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import type { ConversationEntryResponse } from '../../shared/api/contracts';
import { upsertEntry } from '../conversations/reactionsAndThreads';
import { useTranscription } from './transcripts';
import { clock } from './TranscriptReview';
import { VoiceText } from './VoiceText';

vi.mock('../auth/AuthContext', () => ({ useAuth: () => ({ user: { id: 'ben' } }) }));

const url = '/api/v1/attachments/v1/transcript';
const receiver = { provider: 'OpenAICompatible', host: 'speech.example.org', local: false, shared: false };
const on = { available: true, reason: null, receiver };
const job = { state: 'waiting', text: null as string | null, error: null as string | null, nextAttemptAt: null as string | null, canCancel: true };

function Chat({ text = null, texts = [text] }: { text?: string | null; texts?: (string | null)[] }) {
  const transcription = useTranscription('c1');
  return (
    <>
      {transcription.dialog}
      {texts.map((t, i) => <VoiceText key={i} id="v1" text={t} transcription={transcription} pollMs={20} />)}
    </>
  );
}

function serve(routes: Parameters<typeof mockFetch>[0], availability: () => unknown = () => on) {
  let checks = 0;
  mockFetch({
    'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
    'GET /api/v1/conversations/c1/transcription': () => {
      checks++;
      return json(200, availability());
    },
    ...routes,
  });
  return () => checks;
}

describe('Voice notes as text (Phase 92)', () => {
  beforeAll(async () => {
    await initI18n();
    await loadTextSections('pages');
  });
  beforeEach(async () => {
    resetCsrfToken();
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('asks before the first voice note goes out, waits and shows the text', async () => {
    let state = job;
    let asked = 0;
    serve({
      [`POST ${url}`]: () => {
        asked++;
        state = job;
        return json(202, state);
      },
      [`GET ${url}`]: () => json(200, state),
    });
    const user = userEvent.setup();
    const { unmount } = render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    const dialog = screen.getByRole('alertdialog');
    expect(dialog).toHaveTextContent('sent to speech.example.org');
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(asked).toBe(0);

    await user.click(screen.getByRole('button', { name: 'Turn into text' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Waiting for its turn…')).toBeInTheDocument();
    state = { ...job, state: 'running' };
    expect(await screen.findByText('Turning into text…')).toBeInTheDocument();
    state = { ...job, state: 'done', text: 'See you at ten', canCancel: false };
    expect(await screen.findByText('See you at ten')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    unmount();

    // The same receiver needs no second question.
    render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    await waitFor(() => expect(asked).toBe(2));
  });

  it('shows what came with the message and asks only who may correct it', async () => {
    const checks = serve({});
    render(<Chat texts={['Hello', '']} />);
    expect(screen.getByText('Hello')).toBeInTheDocument();
    expect(screen.getByText('No words were recognized.')).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(checks()).toBe(1);
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  it('checks once for a conversation and offers nothing where it is off', async () => {
    const checks = serve({}, () => ({ available: false, reason: 'ai_off', receiver: null }));
    render(<Chat texts={[null, null, null]} />);
    await waitFor(() => expect(checks()).toBe(1));
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(checks()).toBe(1);
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  it('can be cancelled by whoever asked, says why it failed and tries again', async () => {
    localStorage.setItem('chatx.transcription.receiver.ben', 'speech.example.org');
    let state = { ...job, state: 'running', canCancel: false };
    let available = true;
    let refuse = false;
    serve({
      [`POST ${url}`]: () => (refuse ? json(409, { code: 'ai_off' }) : json(202, state)),
      [`GET ${url}`]: () => json(200, state),
      [`POST ${url}/cancel`]: () => {
        state = { ...job, state: 'cancelled', canCancel: false };
        return json(200, state);
      },
    }, () => ({ ...on, available }));
    const user = userEvent.setup();
    render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Turning into text…')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
    state = { ...job, state: 'running', canCancel: true };
    await user.click(await screen.findByRole('button', { name: 'Cancel' }));
    state = { ...job, state: 'failed', error: 'ai_key_rejected', canCancel: false };
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No text. The AI provider did not accept the API key.');

    // Switched off meanwhile: the reason stays, the button goes.
    refuse = true;
    available = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(screen.queryByRole('button')).not.toBeInTheDocument());
    expect(screen.getByRole('alert')).toHaveTextContent('switched off');
  });

  it('reads a long recording with its times and goes to what was said', async () => {
    const lines = [
      { start: 0, end: 12, text: 'Good morning', speaker: 'A', section: 1 },
      { start: 3725, end: 3730, text: 'Thank you', speaker: 'A', section: 2 },
    ];
    let state: object = { ...job, state: 'running', progress: 40 };
    serve({ [`POST ${url}`]: () => json(202, state), [`GET ${url}`]: () => json(200, state) }, () => ({ ...on, available: false, reason: 'ai_off', recordings: true }));
    localStorage.setItem('chatx.transcription.receiver.ben', 'speech.example.org');
    const media = document.createElement('video');
    const play = vi.spyOn(media, 'play').mockResolvedValue();
    function Video({ ready = false }) {
      return <VoiceText id="v1" video text={null} hasTranscript={ready} media={media} transcription={useTranscription('c1')} pollMs={10} />;
    }
    const user = userEvent.setup();
    const { unmount } = render(<Video />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Turning into text… 40% done')).toBeInTheDocument();
    state = { ...job, state: 'done', text: 'Good morning\nThank you', canCancel: false, lines };
    await user.click(await screen.findByRole('button', { name: 'Play from 1:02:05' }));
    expect(media.currentTime).toBe(3725);
    expect(play).toHaveBeenCalledOnce();
    expect(screen.getByText('Speaker A, part 2:')).toBeInTheDocument();
    media.dispatchEvent(new Event('timeupdate'));
    await waitFor(() => expect(screen.getByText('Thank you').closest('li')).toHaveAttribute('aria-current', 'true'));
    unmount();

    // For everybody else it is fetched when they want to read it.
    render(<Video ready />);
    expect(screen.queryByText('Good morning')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show transcript' }));
    expect(await screen.findByText('Good morning')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Hide transcript' }));
    expect(screen.queryByText('Good morning')).not.toBeInTheDocument();
    expect([0, 65.9, 3600].map(clock)).toEqual(['0:00', '1:05', '1:00:00']);
  });

  it('offers nothing for a video where only voice notes are allowed', async () => {
    const checks = serve({});
    function Video() {
      return <VoiceText id="v1" video text={null} transcription={useTranscription('c1')} />;
    }
    render(<Video />);
    await waitFor(() => expect(checks()).toBe(1));
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  const review = { revision: 1, canCorrect: true, corrected: null as object | null, approved: null as object | null };
  const ana = { by: { id: 'ana', displayName: 'Ana', initials: 'A' }, at: '2027-01-01T10:00:00Z' };
  const done = { ...job, state: 'done', canCancel: false };

  it('lets the sender correct and approve a voice note (Phase 94)', async () => {
    const sent: unknown[] = [];
    let refuse = true;
    const checks = serve({
      [`GET ${url}`]: () => json(200, { ...done, text: 'The budjet', review }),
      [`PUT ${url}`]: (init?: RequestInit) => {
        sent.push(JSON.parse(String(init?.body)));
        if (refuse) return json(409, { code: 'transcript_changed' });
        return json(200, { ...done, text: 'The budget', review: { ...review, revision: 3, corrected: ana, approved: ana } });
      },
      [`PUT ${url}/approval`]: (init?: RequestInit) => {
        sent.push(JSON.parse(String(init?.body)));
        return json(200, { ...done, text: 'The budget', review: { ...review, revision: 4, corrected: ana } });
      },
    });
    function Note({ text = 'The budjet', revision = 1 }) {
      return <VoiceText id="v1" text={text} revision={revision} sender="ben" transcription={useTranscription('c1')} />;
    }
    const user = userEvent.setup();
    const { rerender } = render(<Note />);
    await user.click(screen.getByRole('button', { name: 'Correct' }));
    const field = await screen.findByRole('textbox');
    await user.clear(field);
    await user.type(field, 'The budget');

    // What was typed survives a refusal, and is not thrown away without asking.
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Somebody changed this text');
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(within(screen.getByRole('alertdialog')).getAllByRole('button', { name: 'Cancel' })[0]!);
    expect(field).toHaveValue('The budget');
    refuse = false;
    await user.click(screen.getByRole('button', { name: 'Save and approve' }));
    expect(await screen.findByText('Text of the recording, approved')).toBeInTheDocument();
    expect(screen.getByText('The budget')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Take approval back' }));
    expect(await screen.findByText('Text of the recording, written by AI and corrected')).toBeInTheDocument();
    expect(sent).toEqual([
      { revision: 1, approve: false, text: 'The budget' },
      { revision: 1, approve: true, text: 'The budget' },
      { revision: 3, approved: false },
    ]);

    // A newer text from somebody else comes with the message.
    rerender(<Note text="The whole budget" revision={5} />);
    expect(screen.getByText('The whole budget')).toBeInTheDocument();
    expect(checks()).toBe(0);
  });

  it('corrects the lines of a long recording and fetches what others changed', async () => {
    const lines = [{ start: 0, end: 2, text: 'Welcom' }, { start: 5, end: 9, text: 'Ehm' }];
    let found: object = { ...done, text: 'x', lines, review };
    let sent: unknown;
    serve({
      [`GET ${url}`]: () => json(200, found),
      [`PUT ${url}`]: (init?: RequestInit) => {
        sent = JSON.parse(String(init?.body));
        found = { ...done, text: 'Welcome', lines: [{ ...lines[0], text: 'Welcome' }], review: { ...review, revision: 2, corrected: ana } };
        return json(200, found);
      },
    });
    const Recording = ({ revision = 1 }) => <VoiceText id="v1" text={null} hasTranscript revision={revision} transcription={useTranscription('c1')} />;
    const user = userEvent.setup();
    const { rerender } = render(<Recording />);
    await user.click(screen.getByRole('button', { name: 'Show transcript' }));
    await user.click(await screen.findByRole('button', { name: 'Correct' }));
    const first = screen.getByRole('textbox', { name: 'Text at 0:00' });
    await user.type(first, 'e');
    await user.clear(screen.getByRole('textbox', { name: 'Text at 0:05' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/^Corrected by Ana,/)).toBeInTheDocument();
    expect(sent).toEqual({ revision: 1, approve: false, lines: ['Welcome', ''] });

    found = { ...done, text: 'x', lines: [{ ...lines[0], text: 'Welcome all' }], review: { ...review, revision: 3, canCorrect: false, corrected: ana, approved: ana } };
    rerender(<Recording revision={3} />);
    expect(await screen.findByText('Welcome all')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Correct' })).not.toBeInTheDocument();
  });
});

describe('A live update of a transcript', () => {
  it('reaches the message although its version stays, and an older one does not', () => {
    const message = (transcriptRevision: number | null, transcript: string | null, more: object = {}) =>
      ({ id: 'm1', sequence: 1, version: 1, saved: true, attachments: [{ id: 'v1', transcript, transcriptRevision }, { id: 'v2' }], ...more }) as unknown as ConversationEntryResponse;
    const first = [message(null, null)];
    const written = upsertEntry(first, message(1, 'Bring the contacts', { saved: null }));
    expect(written[0]!.attachments![0]!.transcript).toBe('Bring the contacts');
    expect(written[0]!.saved).toBe(true);
    const corrected = upsertEntry(written, message(2, 'Bring the contracts'));
    expect(corrected[0]!.attachments![0]!.transcript).toBe('Bring the contracts');
    expect(upsertEntry(corrected, message(1, 'Bring the contacts'))).toBe(corrected);
    expect(upsertEntry(corrected, message(2, 'Bring the contracts'))).toBe(corrected);
  });
});
