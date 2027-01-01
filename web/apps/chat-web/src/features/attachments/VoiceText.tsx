import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TranscriptLine, VoiceTranscript } from '../../shared/api/contracts';
import { ApiError, getJson, sendJson } from '../../shared/api/httpClient';
import { errorMessage } from '../auth/errors';
import { MeetingNotes } from './MeetingNotes';
import { clock, Marks, Reviewed, statusOf, transcriptLabel, transcriptUrl as url } from './TranscriptReview';
import type { Transcription } from './transcripts';

const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);

/** Under a voice note, a long recording or a video: its text, or the way to it. */
export function VoiceText({ id, text, video = false, hasTranscript = false, revision, status, notes = false, notesRevision, sender, media = null, transcription, pollMs = 2000 }: {
  id: string;
  text: string | null;
  video?: boolean;
  /** Phase 93: there is a text with times, which is fetched when somebody wants to read it. */
  hasTranscript?: boolean;
  /** Phase 94: which text it is, and whether people corrected or approved it. */
  revision?: number | null | undefined;
  status?: string | null | undefined;
  /** Phase 95: there are shared meeting notes, and which. */
  notes?: boolean | undefined;
  notesRevision?: number | null | undefined;
  /** Who sent the recording: they may correct its text, like those who manage the conversation. */
  sender?: string | undefined;
  /** The player, for going to what was said; null when the browser cannot play the file. */
  media?: HTMLMediaElement | null;
  transcription?: Transcription | undefined;
  pollMs?: number;
}) {
  const { t, i18n } = useTranslation();
  const [job, setJob] = useState<VoiceTranscript | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const check = transcription?.check;
  const missing = text === null && !hasTranscript;
  const own = !!sender && sender === transcription?.userId;
  useEffect(() => {
    if (missing || (text !== null && !own)) check?.();
  }, [check, missing, own, text]);

  // The message brings the text to everybody; asking tells whoever waits how far it is.
  const waiting = missing && (job?.state === 'waiting' || job?.state === 'running');
  const long = typeof job?.progress === 'number';
  useEffect(() => {
    if (!waiting) return;
    let current = true;
    const timer = setInterval(() => {
      getJson<VoiceTranscript>(url(id)).then(({ body }) => {
        if (current && body) setJob(body);
      }, () => undefined);
    }, long ? pollMs * 2 : pollMs);
    return () => {
      current = false;
      clearInterval(timer);
    };
  }, [id, long, pollMs, waiting]);

  const run = async (action: '' | '/cancel') => {
    setBusy(true);
    setError(null);
    try {
      if (action === '' && !(await transcription!.accept())) return;
      setJob((await sendJson<VoiceTranscript>('POST', url(id) + action))!);
    } catch (reason) {
      setError(reason);
      if (reason instanceof ApiError && reason.kind === 'http' && unavailable.has(reason.code ?? '')) check?.(true);
    } finally {
      setBusy(false);
    }
  };

  if (job?.lines || hasTranscript) return (
    <Transcript id={id} known={job?.lines ? job : null} revision={revision} media={media}
      notes={(look, seek) => <MeetingNotes id={id} shared={notes} revision={notesRevision} look={look} userId={transcription?.userId} seek={seek} pollMs={pollMs} />} />
  );
  // What came with the message, or the answer to this person's own change when that is newer.
  const answer = job?.state === 'done' && (text === null || (job.review?.revision ?? 0) > (revision ?? 0)) ? job : null;
  const written = answer ? answer.text : text;
  if (written !== null) {
    const shownStatus = answer ? statusOf(answer.review) : status;
    return (
      <div className="cx-voice-text">
        <Reviewed id={id} revision={answer ? answer.review?.revision : revision} status={shownStatus} canCorrect={own || (answer?.review?.canCorrect ?? transcription?.canCorrect === true)} known={null} onChanged={setJob}>
          {written ? (
            <figure>
              <figcaption className="cx-meta">{t(transcriptLabel(shownStatus))}</figcaption>
              <blockquote>{written}</blockquote>
            </figure>
          ) : (
            <span className="cx-meta">{t('transcript.nothing')}</span>
          )}
        </Reviewed>
      </div>
    );
  }

  const problem = error !== null ? errorMessage(error, t) : job?.error ? t(`errors.${job.error}`) : null;
  if (waiting && job) {
    return (
      <div className="cx-voice-text cx-meta">
        <span role="status">
          {job.state === 'running' ? t('transcript.running') : job.nextAttemptAt
            ? t('transcript.again', { time: new Date(job.nextAttemptAt).toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' }) })
            : t('transcript.waiting')}
          {!!job.progress && ` ${t('transcript.progress', { percent: job.progress })}`}
        </span>
        {job.canCancel && <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void run('/cancel')}>{t('transcript.cancel')}</button>}
      </div>
    );
  }
  const possible = video ? transcription?.recordings : transcription?.available;
  if (!possible && problem === null) return null;
  return (
    <div className="cx-voice-text">
      {problem !== null && <span className="cx-meta" role="alert">{t('transcript.failed')} {problem}</span>}
      {possible && (
        <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void run('')}>
          {t(job?.state === 'failed' ? 'transcript.retry' : 'transcript.action')}
        </button>
      )}
    </div>
  );
}

/** Phase 93: the text of a long recording, with times that lead to the place in the player. */
function Transcript({ id, known, revision, media, notes }: {
  id: string;
  known: VoiceTranscript | null;
  revision: number | null | undefined;
  media: HTMLMediaElement | null;
  notes: (look: boolean, seek: ((line: { start: number }) => void) | undefined) => ReactNode;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(known !== null);
  const [found, setFound] = useState(known);
  const [error, setError] = useState<unknown>(null);
  const [now, setNow] = useState(-1);
  const load = useCallback(() => {
    setError(null);
    getJson<VoiceTranscript>(url(id)).then(({ body }) => setFound(body ?? null), setError);
  }, [id]);
  // Fetched when somebody wants to read it, and again when people have corrected or approved it.
  const outdated = found === null || (revision ?? 0) > (found.review?.revision ?? 0);
  useEffect(() => {
    if (open && outdated) load();
  }, [load, open, outdated]);
  useEffect(() => {
    if (!open || !media) return;
    const moved = () => setNow(media.currentTime);
    media.addEventListener('timeupdate', moved);
    return () => media.removeEventListener('timeupdate', moved);
  }, [media, open]);
  const goTo = (line: { start: number }) => {
    if (!media) return;
    media.currentTime = line.start;
    void Promise.resolve(media.play()).catch(() => undefined);
  };
  const lines = found && (found.lines ?? []);
  const sections = (lines ?? []).reduce((most, l) => Math.max(most, l.section ?? 0), 0);
  const speaker = (line: Pick<TranscriptLine, 'speaker' | 'section'>) =>
    sections > 1 ? t('transcript.speakerInPart', { name: line.speaker, part: line.section }) : t('transcript.speaker', { name: line.speaker });
  return (
    <div className="cx-voice-text">
      <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={open} onClick={() => setOpen(!open)}>{t(open ? 'transcript.hide' : 'transcript.show')}</button>
      {open && error !== null && <span className="cx-meta" role="alert">{errorMessage(error, t)} <button type="button" className="btn btn-sm btn-link p-0" onClick={load}>{t('transcript.retry')}</button></span>}
      {open && lines === null && error === null && <span className="cx-meta" role="status">{t('auth.working')}</span>}
      {open && found && lines && (
        <Reviewed id={id} revision={found.review?.revision} status={statusOf(found.review)} canCorrect={found.review?.canCorrect === true} known={found} onChanged={setFound} seek={media ? goTo : undefined} speaker={speaker}>
          {lines.length === 0 ? <span className="cx-meta">{t('transcript.nothing')}</span> : (
            <figure className="cx-transcript">
              <figcaption className="cx-meta">{t(transcriptLabel(statusOf(found.review)))}{sections > 1 && ` · ${t('transcript.partsHint')}`}</figcaption>
              <ol tabIndex={0} aria-label={t('transcript.label')}>
                {lines.map((line, i) => (
                  <li key={i} aria-current={now >= line.start && now < (lines[i + 1]?.start ?? Infinity) ? 'true' : undefined}>
                    {media
                      ? <button type="button" className="btn btn-sm btn-link p-0" aria-label={t('transcript.playFrom', { time: clock(line.start) })} onClick={() => goTo(line)}>{clock(line.start)}</button>
                      : <span className="cx-meta">{clock(line.start)}</span>}
                    <span>{line.speaker && <strong>{speaker(line)}: </strong>}{line.text}</span>
                  </li>
                ))}
              </ol>
            </figure>
          )}
          <Marks review={found.review} />
        </Reviewed>
      )}
      {notes(open && found?.review?.canCorrect === true, media ? goTo : undefined)}
    </div>
  );
}
