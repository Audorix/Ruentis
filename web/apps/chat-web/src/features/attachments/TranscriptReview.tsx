import { useState, type FormEvent, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import type { TranscriptReview, VoiceTranscript } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';

/** 0:07, 12:05, 1:02:05. */
export function clock(seconds: number) {
  const whole = Math.floor(seconds);
  const two = (n: number) => String(n).padStart(2, '0');
  const hours = Math.floor(whole / 3600);
  return `${hours ? `${hours}:${two(Math.floor(whole / 60) % 60)}` : Math.floor(whole / 60)}:${two(whole % 60)}`;
}

export const transcriptUrl = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/transcript`;

export const transcriptLabel = (status: string | null | undefined) =>
  status === 'approved' ? 'transcript.labelApproved' : status === 'corrected' ? 'transcript.labelCorrected' : 'transcript.label';

export const statusOf = (review: TranscriptReview | null | undefined) => (review?.approved ? 'approved' : review?.corrected ? 'corrected' : null);

/** Phase 94: the text that is shown, with ways to correct and approve it for whoever may. */
export function Reviewed({ id, revision, status, canCorrect, known, onChanged, seek, speaker, children }: {
  id: string;
  /** What the person sees: the server refuses changes to anything else. */
  revision: number | null | undefined;
  status: string | null | undefined;
  canCorrect: boolean;
  /** The whole text, where it has been fetched already. */
  known: VoiceTranscript | null;
  onChanged: (transcript: VoiceTranscript) => void;
  seek?: ((line: { start: number }) => void) | undefined;
  speaker?: (line: { speaker?: string | null; section?: number | null }) => ReactNode;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState<VoiceTranscript | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const attempt = async (work: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };
  const begin = () => attempt(async () => setEditing(known ?? (await getJson<VoiceTranscript>(transcriptUrl(id))).body ?? null));
  const approve = (approved: boolean) =>
    attempt(async () => onChanged((await sendJson<VoiceTranscript>('PUT', `${transcriptUrl(id)}/approval`, { revision, approved }))!));
  const save = (body: object) =>
    attempt(async () => {
      onChanged((await sendJson<VoiceTranscript>('PUT', transcriptUrl(id), body))!);
      setEditing(null);
    });
  const problem = error !== null && <span className="cx-meta" role="alert">{errorMessage(error, t)}</span>;
  if (editing) {
    return <Editor transcript={editing} busy={busy} problem={problem} seek={seek} speaker={speaker} onSave={(body) => void save(body)} onClose={() => { setError(null); setEditing(null); }} />;
  }
  const link = (text: string, action: () => unknown) => <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void action()}>{text}</button>;
  return (
    <>
      {children}
      {canCorrect && typeof revision === 'number' && (
        <>
          {link(t('transcript.correct'), begin)}
          {status === 'approved' ? link(t('transcript.withdraw'), () => approve(false)) : link(t('transcript.approve'), () => approve(true))}
        </>
      )}
      {problem}
    </>
  );
}

/** Who corrected and approved a text, and when. */
export function Marks({ review }: { review: TranscriptReview | null | undefined }) {
  const { t, i18n } = useTranslation();
  const mark = (key: 'correctedBy' | 'approvedBy', done: TranscriptReview['corrected']) =>
    done && t(`transcript.${key}`, { name: done.by?.displayName ?? t('conversations.someone'), date: formatDateTime(done.at, i18n.language) });
  const marks = [mark('correctedBy', review?.corrected ?? null), mark('approvedBy', review?.approved ?? null)].filter(Boolean);
  return marks.length > 0 ? <span className="cx-meta">{marks.join(' · ')}</span> : null;
}

function Editor({ transcript, busy, problem, seek, speaker, onSave, onClose }: {
  transcript: VoiceTranscript;
  busy: boolean;
  problem: ReactNode;
  seek?: ((line: { start: number }) => void) | undefined;
  speaker?: ((line: { speaker?: string | null; section?: number | null }) => ReactNode) | undefined;
  onSave: (body: object) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [changed, setChanged] = useState(false);
  const { lines } = transcript;
  // The fields keep their own text: a recording of four hours has more than a thousand of them.
  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const texts = new FormData(event.currentTarget).getAll('text').map(String);
    const approve = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'approve';
    onSave({ revision: transcript.review?.revision, approve, ...(lines ? { lines: texts } : { text: texts[0] }) });
  };
  const close = async () => {
    if (!changed || (await confirm({ title: t('transcript.discardTitle'), text: t('transcript.discardText'), confirmLabel: t('transcript.discard') }))) onClose();
  };
  return (
    <>
      <form className="cx-transcript is-editing" onSubmit={submit} onInput={() => setChanged(true)}>
        <p className="cx-meta mb-0">{t('transcript.hint')}{lines && ` ${t('transcript.linesHint')}`}</p>
        {lines ? (
          <ol>
            {lines.map((line, i) => (
              <li key={i}>
                {seek
                  ? <button type="button" className="btn btn-sm btn-link p-0" aria-label={t('transcript.playFrom', { time: clock(line.start) })} onClick={() => seek(line)}>{clock(line.start)}</button>
                  : <span className="cx-meta">{clock(line.start)}</span>}
                <span>
                  {line.speaker && <strong className="cx-meta">{speaker?.(line)}</strong>}
                  <textarea name="text" className="form-control form-control-sm" rows={1 + Math.floor(line.text.length / 60)} maxLength={5000} defaultValue={line.text} aria-label={t('transcript.lineAt', { time: clock(line.start) })} />
                </span>
              </li>
            ))}
          </ol>
        ) : (
          <textarea name="text" className="form-control" rows={3 + Math.floor((transcript.text ?? '').length / 60)} maxLength={50000} defaultValue={transcript.text ?? ''} aria-label={t('transcript.labelCorrected')} autoFocus />
        )}
        {problem}
        <div className="cx-transcript-actions">
          <button type="submit" value="approve" className="btn btn-sm btn-primary" disabled={busy}>{t('transcript.saveAndApprove')}</button>
          <button type="submit" value="save" className="btn btn-sm btn-outline-primary" disabled={busy}>{t('transcript.save')}</button>
          <button type="button" className="btn btn-sm btn-link" disabled={busy} onClick={() => void close()}>{t('transcript.cancel')}</button>
        </div>
      </form>
      {createPortal(dialog, document.body)}
    </>
  );
}
