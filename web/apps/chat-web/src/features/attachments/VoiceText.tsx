import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TranscriptLine, VoiceTranscript } from '../../shared/api/contracts';
import { ApiError, getJson, sendJson } from '../../shared/api/httpClient';
import { errorMessage } from '../auth/errors';
import type { Transcription } from './transcripts';

const url = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/transcript`;
const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);

/** 0:07, 12:05, 1:02:05. */
export function clock(seconds: number) {
  const whole = Math.floor(seconds);
  const two = (n: number) => String(n).padStart(2, '0');
  const hours = Math.floor(whole / 3600);
  return `${hours ? `${hours}:${two(Math.floor(whole / 60) % 60)}` : Math.floor(whole / 60)}:${two(whole % 60)}`;
}

/** Under a voice note, a long recording or a video: its text, or the way to it. */
export function VoiceText({ id, text, video = false, hasTranscript = false, media = null, transcription, pollMs = 2000 }: {
  id: string;
  text: string | null;
  video?: boolean;
  /** Phase 93: there is a text with times, which is fetched when somebody wants to read it. */
  hasTranscript?: boolean;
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
  useEffect(() => {
    if (missing) check?.();
  }, [check, missing]);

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

  if (job?.lines || hasTranscript) return <Transcript id={id} known={job?.lines ?? null} media={media} />;
  const written = text ?? (job?.state === 'done' ? job.text : null);
  if (written !== null) {
    return written ? (
      <figure className="cx-voice-text">
        <figcaption className="cx-meta">{t('transcript.label')}</figcaption>
        <blockquote>{written}</blockquote>
      </figure>
    ) : (
      <p className="cx-voice-text cx-meta">{t('transcript.nothing')}</p>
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
function Transcript({ id, known, media }: { id: string; known: TranscriptLine[] | null; media: HTMLMediaElement | null }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(known !== null);
  const [lines, setLines] = useState(known);
  const [error, setError] = useState<unknown>(null);
  const [now, setNow] = useState(-1);
  const load = () => {
    setError(null);
    getJson<VoiceTranscript>(url(id)).then(({ body }) => setLines(body?.lines ?? []), setError);
  };
  const toggle = () => {
    if (!open && lines === null) load();
    setOpen(!open);
  };
  useEffect(() => {
    if (!open || !media) return;
    const moved = () => setNow(media.currentTime);
    media.addEventListener('timeupdate', moved);
    return () => media.removeEventListener('timeupdate', moved);
  }, [media, open]);
  const goTo = (line: TranscriptLine) => {
    if (!media) return;
    media.currentTime = line.start;
    void Promise.resolve(media.play()).catch(() => undefined);
  };
  const sections = Math.max(0, ...(lines ?? []).map((l) => l.section ?? 0));
  const speaker = (line: TranscriptLine) =>
    sections > 1 ? t('transcript.speakerInPart', { name: line.speaker, part: line.section }) : t('transcript.speaker', { name: line.speaker });
  return (
    <div className="cx-voice-text">
      <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={open} onClick={toggle}>{t(open ? 'transcript.hide' : 'transcript.show')}</button>
      {open && error !== null && <span className="cx-meta" role="alert">{errorMessage(error, t)} <button type="button" className="btn btn-sm btn-link p-0" onClick={load}>{t('transcript.retry')}</button></span>}
      {open && lines === null && error === null && <span className="cx-meta" role="status">{t('auth.working')}</span>}
      {open && lines?.length === 0 && <span className="cx-meta">{t('transcript.nothing')}</span>}
      {open && !!lines?.length && (
        <figure className="cx-transcript">
          <figcaption className="cx-meta">{t('transcript.label')}{sections > 1 && ` ${t('transcript.partsHint')}`}</figcaption>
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
    </div>
  );
}
