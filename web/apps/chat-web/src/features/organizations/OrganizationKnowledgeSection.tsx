import { useCallback, useEffect, useId, useState, type ChangeEvent, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { KnowledgeSource } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { Field, FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './knowledgeApi';
import { KnowledgeTestsPanel } from './KnowledgeTestsPanel';

type Kind = KnowledgeSource['kind'];
const kinds: Kind[] = ['question', 'page', 'document'];
const files = '.txt,.md,.markdown,.docx';
const maxText = 100_000;

/** Phase 98: the questions, pages and documents AI answers may be based on. */
export function OrganizationKnowledgeSection({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [sources, setSources] = useState<KnowledgeSource[] | null>(null);
  const [open, setOpen] = useState<{ id: string; what: 'text' | 'change'; title: string; text: string } | null>(null);
  const [kind, setKind] = useState<Kind>('question');
  const [question, setQuestion] = useState('');
  const [answer, setAnswer] = useState('');
  const [address, setAddress] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(() => api.listKnowledge(organizationId).then(setSources), [organizationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
    // Also after an error: another administrator may have changed the list.
    await load().catch(() => undefined);
  };

  const add = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      if (kind === 'question') {
        await api.addQuestion(organizationId, question, answer);
        setQuestion('');
        setAnswer('');
      } else {
        await api.addPage(organizationId, address.trim());
        setAddress('');
      }
    });
  };
  /** One file after the other: the first one that does not work stops the rest. */
  const upload = (event: ChangeEvent<HTMLInputElement>, replace?: KnowledgeSource) => {
    const chosen = [...(event.target.files ?? [])];
    event.target.value = '';
    if (chosen.length === 0) return;
    void run(async () => {
      if (replace) await api.replaceDocument(organizationId, replace.id, chosen[0]!);
      else for (const file of chosen) await api.addDocument(organizationId, file);
      setOpen(null);
    });
  };
  const show = (source: KnowledgeSource, what: 'text' | 'change') => {
    if (open?.id === source.id && open.what === what) return setOpen(null);
    void run(async () => setOpen({ id: source.id, what, title: source.title, text: await api.readKnowledge(organizationId, source.id) }));
  };
  const save = (event: FormEvent, source: KnowledgeSource) => {
    event.preventDefault();
    void run(async () => {
      await api.changeKnowledge(organizationId, source.id, open!.title, source.kind === 'question' ? open!.text : null);
      setOpen(null);
    });
  };
  const check = (source: KnowledgeSource) =>
    void run(async () => {
      await api.checkPage(organizationId, source.id);
      setOpen(null);
    });
  const withdraw = async (source: KnowledgeSource) => {
    if (!(await confirm({ title: t('knowledge.withdrawTitle', { title: source.title }), text: t('knowledge.withdrawText'), confirmLabel: t('knowledge.withdraw') }))) return;
    await run(async () => {
      await api.withdrawKnowledge(organizationId, source.id);
      setOpen(null);
    });
  };

  const when = (date: string) => formatDateTime(date, i18n.language);
  const button = (source: KnowledgeSource, what: 'text' | 'change' | 'check' | 'withdraw', onClick: () => void, expanded?: boolean) => (
    <button type="button" className={`btn btn-sm btn-outline-${what === 'withdraw' ? 'danger' : 'primary'}`} disabled={busy} aria-expanded={expanded}
      aria-label={t(`knowledge.${what}Named`, { title: source.title })} onClick={onClick}>
      {t(`knowledge.${what}`)}
    </button>
  );

  return (
    <section className="cx-card" aria-labelledby="org-knowledge-title" aria-busy={busy}>
      {dialog}
      <h2 id="org-knowledge-title" className="cx-card-title">{t('knowledge.title')}</h2>
      <p className="cx-muted">{t('knowledge.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {sources?.length === 0 && <p>{t('knowledge.none')}</p>}
      {sources && sources.length > 0 && (
        <ul className="list-unstyled">
          {sources.map((source) => (
            <li key={source.id} className="cx-deleted-item">
              <div className="d-flex flex-wrap align-items-center gap-2">
                <div className="flex-grow-1 text-break">
                  <strong>{source.title}</strong> <span className="cx-tag">{t(`knowledge.kinds.${source.kind}`)}</span>
                  {source.address && <div><a href={source.address} target="_blank" rel="noopener noreferrer">{source.address}</a></div>}
                  {source.fileName && <div>{source.fileName}</div>}
                  {source.problem && (
                    <div className="text-danger">
                      {t(`errors.${source.problem}`)} {t(source.inUse ? 'knowledge.stillUsed' : 'knowledge.notUsed')}
                    </div>
                  )}
                  <div className="cx-muted small">
                    {source.approvedBy ? t('knowledge.approvedBy', { name: source.approvedBy, date: when(source.approvedAtUtc) }) : t('knowledge.approved', { date: when(source.approvedAtUtc) })}
                    {source.changedAtUtc !== source.approvedAtUtc && <> · {t('knowledge.changed', { date: when(source.changedAtUtc) })}</>}
                    {source.checkedAtUtc && <> · {t('knowledge.checked', { date: when(source.checkedAtUtc) })}</>}
                  </div>
                </div>
                <div className="d-flex flex-wrap gap-2">
                  {source.kind !== 'question' && source.inUse && button(source, 'text', () => show(source, 'text'), open?.id === source.id && open.what === 'text')}
                  {source.kind === 'page' && button(source, 'check', () => check(source))}
                  {button(source, 'change', () => show(source, 'change'), open?.id === source.id && open.what === 'change')}
                  {button(source, 'withdraw', () => void withdraw(source))}
                </div>
              </div>
              {open?.id === source.id && open.what === 'text' && (
                <div className="cx-subpanel mt-2 cx-knowledge-text" role="region" tabIndex={0} aria-label={t('knowledge.textNamed', { title: source.title })}>{open.text}</div>
              )}
              {open?.id === source.id && open.what === 'change' && (
                <form className="cx-subpanel mt-2" aria-label={t('knowledge.changeNamed', { title: source.title })} onSubmit={(event) => save(event, source)}>
                  <Field label={t(source.kind === 'question' ? 'knowledge.question' : 'knowledge.name')} value={open.title} maxLength={300} onChange={(e) => setOpen({ ...open, title: e.target.value })} />
                  {source.kind === 'question' && <Answer value={open.text} onChange={(text) => setOpen({ ...open, text })} />}
                  {source.kind === 'document' && <FileField label={t('knowledge.newFile')} busy={busy} onChange={(event) => upload(event, source)} />}
                  <div className="d-flex gap-2">
                    <button type="submit" className="btn btn-sm btn-primary" disabled={busy || !open.title.trim() || (source.kind === 'question' && !open.text.trim())}>{t('knowledge.save')}</button>
                    <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setOpen(null)}>{t('knowledge.cancel')}</button>
                  </div>
                </form>
              )}
            </li>
          ))}
        </ul>
      )}
      <h3 id="org-knowledge-new" className="h6 mt-3">{t('knowledge.new')}</h3>
      <form onSubmit={add} aria-labelledby="org-knowledge-new">
        <div className="d-flex flex-wrap gap-3 mb-3" role="radiogroup" aria-label={t('knowledge.kind')}>
          {kinds.map((k) => (
            <div key={k} className="form-check">
              <input id={`org-knowledge-${k}`} type="radio" name="org-knowledge-kind" className="form-check-input" checked={kind === k} onChange={() => setKind(k)} />
              <label htmlFor={`org-knowledge-${k}`} className="form-check-label">{t(`knowledge.kinds.${k}`)}</label>
            </div>
          ))}
        </div>
        {kind === 'question' && (
          <>
            <Field label={t('knowledge.question')} value={question} maxLength={300} onChange={(e) => setQuestion(e.target.value)} />
            <Answer value={answer} onChange={setAnswer} />
          </>
        )}
        {kind === 'page' && (
          <Field label={t('knowledge.address')} hint={t('knowledge.addressHint')} type="url" placeholder="https://" value={address} maxLength={500} onChange={(e) => setAddress(e.target.value)} />
        )}
        {kind === 'document' ? (
          <FileField label={t('knowledge.file')} multiple busy={busy} onChange={upload} />
        ) : (
          <button type="submit" className="btn btn-primary" disabled={busy || (kind === 'question' ? !question.trim() || !answer.trim() : !address.trim())}>
            {t(busy && kind === 'page' ? 'knowledge.reading' : 'knowledge.add')}
          </button>
        )}
      </form>
      <KnowledgeTestsPanel organizationId={organizationId} hasSources={!!sources?.some((source) => source.inUse)} />
    </section>
  );
}

function Answer({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <div className="mb-3">
      <label htmlFor={id} className="form-label">{t('knowledge.answer')}</label>
      <textarea id={id} className="form-control" rows={4} maxLength={maxText} value={value} onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}

function FileField({ label, multiple = false, busy, onChange }: { label: string; multiple?: boolean; busy: boolean; onChange: (event: ChangeEvent<HTMLInputElement>) => void }) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <div className="mb-3">
      <label htmlFor={id} className="form-label">{label}</label>
      <input id={id} type="file" accept={files} multiple={multiple} className="form-control" aria-describedby={`${id}-hint`} disabled={busy} onChange={onChange} />
      <div id={`${id}-hint`} className="form-text">{t('knowledge.fileHint')}</div>
    </div>
  );
}
