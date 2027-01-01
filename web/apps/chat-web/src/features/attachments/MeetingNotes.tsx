import { useCallback, useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import type { MeetingNotesResponse, NoteItem } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import { receiverName } from '../organizations/aiApi';
import { clock } from './TranscriptReview';

const url = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/notes`;
const lists = ['summary', 'decisions', 'tasks'] as const;
type List = (typeof lists)[number];
type Seek = ((line: { start: number }) => void) | undefined;

/**
 * Phase 95: notes of a recorded meeting. The AI writes a draft when somebody asks; whoever may correct the transcript
 * corrects it and shares it with everybody who can read the message.
 */
export function MeetingNotes({ id, shared, revision, look, userId, seek, pollMs = 2000 }: {
  id: string;
  /** There are shared notes, for everybody. */
  shared: boolean;
  /** Changes when they do; known after they were shared once. */
  revision: number | null | undefined;
  /** The transcript is open, and this person may correct it: then a draft, or the way to one, is shown as well. */
  look: boolean;
  userId: string | undefined;
  seek: Seek;
  pollMs?: number;
}) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [open, setOpen] = useState(false);
  const [found, setFound] = useState<MeetingNotesResponse | null>(null);
  const [editing, setEditing] = useState<MeetingNotesResponse | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const wanted = look || open;
  // Of two answers, the one that was asked for last counts.
  const asked = useRef(0);
  const show = (value: MeetingNotesResponse | null) => {
    asked.current++;
    setFound(value);
  };
  const load = useCallback(() => {
    const mine = ++asked.current;
    setError(null);
    getJson<MeetingNotesResponse>(url(id)).then(({ body }) => mine === asked.current && setFound(body ?? null), (reason) => mine === asked.current && setError(reason));
  }, [id]);
  useEffect(() => {
    if (wanted) load();
  }, [load, revision, wanted]);
  const waiting = wanted && (found?.state === 'waiting' || found?.state === 'running');
  useEffect(() => {
    if (!waiting) return;
    const timer = setInterval(load, pollMs);
    return () => clearInterval(timer);
  }, [load, pollMs, waiting]);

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
  const post = (action: '' | '/cancel') => attempt(async () => show((await sendJson<MeetingNotesResponse>('POST', url(id) + action))!));
  const write = async () => {
    const receiver = found?.receiver ? receiverName(found.receiver, t) : '';
    const key = `chatx.notes.receiver.${userId ?? ''}`;
    let known = false;
    try { known = localStorage.getItem(key) === receiver; } catch { /* it is asked every time */ }
    if (!known) {
      if (!(await confirm({ title: t('notes.consentTitle'), text: t('notes.consentText', { receiver }), confirmLabel: t('notes.write'), tone: 'primary' }))) return;
      try { localStorage.setItem(key, receiver); } catch { /* it is asked again next time */ }
    }
    await post('');
  };
  const save = (body: object) =>
    attempt(async () => {
      show((await sendJson<MeetingNotesResponse>('PUT', url(id), body))!);
      setEditing(null);
      setOpen(true);
    });
  const remove = async () => {
    if (!(await confirm({ title: t('notes.deleteTitle'), text: t('notes.deleteText'), confirmLabel: t('notes.delete') }))) return;
    await attempt(async () => {
      await sendJson('DELETE', `${url(id)}?revision=${found!.revision}`);
      load();
    });
  };

  const link = (text: string, action: () => unknown) => <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void action()}>{text}</button>;
  const problem = error !== null && <span className="cx-meta" role="alert">{errorMessage(error, t)}</span>;
  const done = found?.state === 'done' ? found : null;
  const visible = done !== null && (open || !done.shared);
  const mark = (key: 'editedBy' | 'sharedBy', made: MeetingNotesResponse['shared']) =>
    made && t(`notes.${key}`, { name: made.by?.displayName ?? t('conversations.someone'), date: formatDateTime(made.at, i18n.language) });

  let content: ReactNode;
  if (editing) {
    content = <Editor notes={editing} busy={busy} problem={problem} seek={seek} onSave={(body) => void save(body)} onClose={() => { setError(null); setEditing(null); load(); }} />;
  } else if (visible) {
    content = (
      <section className="cx-notes" aria-label={t('notes.title')}>
        <p className="cx-meta mb-0">
          {[t(done.shared ? 'notes.label' : 'notes.draft'), mark('editedBy', done.edited), mark('sharedBy', done.shared)].filter(Boolean).join(' · ')}
        </p>
        {lists.every((list) => !done[list]?.length) && <p className="mb-0">{t('notes.empty')}</p>}
        {lists.filter((list) => done[list]?.length).map((list) => (
          <div key={list}>
            <h4>{t(`notes.${list}`)}</h4>
            <ul>{done[list]!.map((item, i) => <li key={i}>{item.who && <strong>{item.who}: </strong>}{item.text} <Moments item={item} seek={seek} /></li>)}</ul>
          </div>
        ))}
        {done.canEdit && (
          <div className="cx-transcript-actions">
            {link(t(done.shared ? 'notes.edit' : 'notes.correct'), () => { setError(null); setEditing(done); })}
            {done.shared
              ? link(t('notes.takeBack'), () => save({ revision: done.revision, summary: done.summary, decisions: done.decisions, tasks: done.tasks, share: false }))
              : link(t('notes.delete'), remove)}
          </div>
        )}
        {problem}
      </section>
    );
  } else if (waiting && found) {
    content = (
      <span className="cx-meta">
        <span role="status">
          {found.state === 'running' ? t('notes.running') : found.nextAttemptAt
            ? t('transcript.again', { time: new Date(found.nextAttemptAt).toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' }) })
            : t('transcript.waiting')}
        </span>{' '}
        {found.canCancel && link(t('transcript.cancel'), () => post('/cancel'))}
        {problem}
      </span>
    );
  } else if (look && found && !done) {
    content = (
      <>
        {found.state === 'failed' && found.error && error === null && <span className="cx-meta" role="alert">{t('notes.failed')} {t(`errors.${found.error}`)}</span>}
        {problem}
        {found.canWrite && link(t(found.state === 'failed' ? 'transcript.retry' : 'notes.write'), write)}
      </>
    );
  } else if (open) {
    content = problem || <span className="cx-meta" role="status">{t(found ? 'notes.gone' : 'auth.working')}</span>;
  }
  return (
    <>
      {(shared || done?.shared) && !editing && (
        <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={open} onClick={() => setOpen(!open)}>{t(open ? 'notes.hide' : 'notes.show')}</button>
      )}
      {content}
      {createPortal(dialog, document.body)}
    </>
  );
}

function Moments({ item, seek }: { item: NoteItem; seek: Seek }) {
  const { t } = useTranslation();
  return item.moments.map((start) => seek
    ? <button key={start} type="button" className="btn btn-sm btn-link p-0 me-2" aria-label={t('transcript.playFrom', { time: clock(start) })} onClick={() => seek({ start })}>{clock(start)}</button>
    : <span key={start} className="cx-meta me-2">{clock(start)}</span>);
}

function Editor({ notes, busy, problem, seek, onSave, onClose }: {
  notes: MeetingNotesResponse;
  busy: boolean;
  problem: ReactNode;
  seek: Seek;
  onSave: (body: object) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [changed, setChanged] = useState(false);
  const [items, setItems] = useState<Record<List, NoteItem[]>>(() => ({ summary: notes.summary ?? [], decisions: notes.decisions ?? [], tasks: notes.tasks ?? [] }));
  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const people = form.getAll('who').map(String);
    const read = (list: List) => form.getAll(list).map((text, i) => ({ text: String(text), moments: items[list][i]!.moments, ...(list === 'tasks' ? { who: people[i] } : {}) }));
    const share = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'share';
    onSave({ revision: notes.revision, summary: read('summary'), decisions: read('decisions'), tasks: read('tasks'), share });
  };
  const close = async () => {
    if (!changed || (await confirm({ title: t('transcript.discardTitle'), text: t('notes.discardText'), confirmLabel: t('transcript.discard') }))) onClose();
  };
  return (
    <>
      <form className="cx-notes cx-transcript is-editing" aria-label={t('notes.title')} onSubmit={submit} onInput={() => setChanged(true)}>
        <p className="cx-meta mb-0">{t('notes.hint')}</p>
        {lists.map((list) => (
          <fieldset key={list}>
            <legend>{t(`notes.${list}`)}</legend>
            {items[list].map((item, i) => (
              <div key={i} className="cx-note">
                {list === 'tasks' && <input name="who" className="form-control form-control-sm" maxLength={200} defaultValue={item.who ?? ''} placeholder={t('notes.who')} aria-label={t('notes.whoOf', { number: i + 1 })} />}
                <textarea name={list} className="form-control form-control-sm" rows={1 + Math.floor(item.text.length / 60)} maxLength={2000} defaultValue={item.text}
                  aria-label={`${t(`notes.${list}`)} ${i + 1}`} autoFocus={changed && !item.text && i === items[list].length - 1} />
                <Moments item={item} seek={seek} />
              </div>
            ))}
            {items[list].length < 100 && (
              <button type="button" className="btn btn-sm btn-link p-0" onClick={() => { setChanged(true); setItems({ ...items, [list]: [...items[list], { text: '', moments: [] }] }); }}>{t(`notes.add.${list}`)}</button>
            )}
          </fieldset>
        ))}
        {problem}
        <div className="cx-transcript-actions">
          <button type="submit" value="share" className="btn btn-sm btn-primary" disabled={busy}>{t(notes.shared ? 'notes.saveShared' : 'notes.share')}</button>
          {!notes.shared && <button type="submit" value="save" className="btn btn-sm btn-outline-primary" disabled={busy}>{t('notes.save')}</button>}
          <button type="button" className="btn btn-sm btn-link" disabled={busy} onClick={() => void close()}>{t('transcript.cancel')}</button>
        </div>
      </form>
      {createPortal(dialog, document.body)}
    </>
  );
}
