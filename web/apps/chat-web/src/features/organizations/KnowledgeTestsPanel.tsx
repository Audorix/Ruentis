import { useCallback, useEffect, useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { KnowledgeTestResult, KnowledgeTestRun, KnowledgeTests } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import { receiverName } from './aiApi';
import * as api from './knowledgeApi';

const pollMs = 3000;

/** Phase 99: questions that show whether answers from the approved knowledge are right, before and after a change. */
export function KnowledgeTestsPanel({ organizationId, hasSources }: { organizationId: string; hasSources: boolean }) {
  const { t, i18n } = useTranslation();
  const [tests, setTests] = useState<KnowledgeTests | null>(null);
  const [editing, setEditing] = useState<{ id: string; question: string; expected: string } | null>(null);
  const [question, setQuestion] = useState('');
  const [expected, setExpected] = useState('');
  const [open, setOpen] = useState<string | null>(null);
  const [results, setResults] = useState<{ run: string; items: KnowledgeTestResult[] } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  // Again when the first source arrives or the last one goes: then the questions can, or can no longer, be asked.
  const load = useCallback(() => api.getTests(organizationId).then(setTests), [organizationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load, hasSources]);

  const running = tests?.runs.find((run) => run.state === 'running');
  useEffect(() => {
    if (!running) return;
    const timer = setInterval(() => void load().catch(() => undefined), pollMs);
    return () => clearInterval(timer);
  }, [running?.id, load]); // eslint-disable-line react-hooks/exhaustive-deps

  const shown = tests?.runs.find((run) => run.id === open);
  useEffect(() => {
    if (!open) return;
    let current = true;
    api.getTestResults(organizationId, open).then((items) => current && setResults({ run: open, items }), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId, open, shown?.asked, hasSources]);

  const run = async (action: () => Promise<KnowledgeTests | void>) => {
    setBusy(true);
    setError(null);
    try {
      const changed = await action();
      if (changed) setTests(changed);
      else await load();
      return true;
    } catch (reason) {
      setError(reason);
      return false;
    } finally {
      setBusy(false);
    }
  };
  const add = async (event: FormEvent) => {
    event.preventDefault();
    if (await run(() => api.saveTest(organizationId, null, question, expected))) {
      setQuestion('');
      setExpected('');
    }
  };
  const save = async (event: FormEvent) => {
    event.preventDefault();
    if (editing && (await run(() => api.saveTest(organizationId, editing.id, editing.question, editing.expected)))) setEditing(null);
  };
  const start = () =>
    run(async () => {
      const started = await api.startTests(organizationId, i18n.language.split('-')[0]!);
      setOpen(started.runs[0]?.id ?? null);
      return started;
    });

  if (!tests) return error !== null ? <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert> : null;
  if (!hasSources && tests.questions.length === 0 && tests.runs.length === 0) return null;
  return (
    <section className="mt-4" aria-labelledby="org-knowledge-tests">
      <h3 id="org-knowledge-tests" className="h6">{t('knowledge.tests.title')}</h3>
      <p className="cx-muted">{t('knowledge.tests.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {tests.questions.length > 0 && (
        <ul className="list-unstyled">
          {tests.questions.map((item) => (
            <li key={item.id} className="cx-deleted-item">
              {editing?.id === item.id ? (
                <form className="cx-subpanel" aria-label={t('knowledge.tests.changeNamed', { question: item.question })} onSubmit={(event) => void save(event)}>
                  <Fields question={editing.question} expected={editing.expected} onChange={(question, expected) => setEditing({ id: item.id, question, expected })} />
                  <div className="d-flex gap-2">
                    <button type="submit" className="btn btn-sm btn-primary" disabled={busy || !editing.question.trim()}>{t('knowledge.tests.save')}</button>
                    <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing(null)}>{t('knowledge.tests.cancel')}</button>
                  </div>
                </form>
              ) : (
                <div className="d-flex flex-wrap align-items-center gap-2">
                  <div className="flex-grow-1 text-break">
                    <strong>{item.question}</strong>
                    <div className="cx-muted small">{item.expected ? t('knowledge.tests.expects', { text: item.expected }) : t('knowledge.tests.none')}</div>
                  </div>
                  <div className="d-flex gap-2">
                    <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('knowledge.tests.changeNamed', { question: item.question })}
                      onClick={() => setEditing({ id: item.id, question: item.question, expected: item.expected ?? '' })}>{t('knowledge.tests.change')}</button>
                    <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('knowledge.tests.removeNamed', { question: item.question })}
                      onClick={() => void run(async () => { await api.deleteTest(organizationId, item.id); })}>{t('knowledge.tests.remove')}</button>
                  </div>
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
      <form className="mt-3" aria-label={t('knowledge.tests.add')} onSubmit={(event) => void add(event)}>
        <Fields question={question} expected={expected} onChange={(q, e) => { setQuestion(q); setExpected(e); }} />
        <button type="submit" className="btn btn-outline-primary" disabled={busy || !question.trim()}>{t('knowledge.tests.add')}</button>
      </form>
      {tests.questions.length > 0 && (
        <div className="mt-3">
          {tests.reason ? <p>{t(`errors.${tests.reason}`)}</p> : tests.receiver && <p className="cx-muted small">{t('knowledge.tests.receiver', { receiver: receiverName(tests.receiver, t) })}</p>}
          <div className="d-flex flex-wrap align-items-center gap-3">
            {running ? (
              <>
                <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => void run(() => api.stopTests(organizationId, running.id))}>{t('knowledge.tests.stop')}</button>
                <span role="status">{t('knowledge.tests.running', { asked: running.asked, total: running.total })}</span>
              </>
            ) : (
              <button type="button" className="btn btn-primary" disabled={busy || !!tests.reason} onClick={() => void start()}>{t('knowledge.tests.run')}</button>
            )}
          </div>
        </div>
      )}
      {tests.runs.length > 0 && (
        <>
          <h4 className="h6 mt-3">{t('knowledge.tests.runs')}</h4>
          <ul className="list-unstyled">
            {tests.runs.map((item) => (
              <li key={item.id} className="cx-deleted-item">
                <Run run={item} open={open === item.id} onToggle={() => setOpen(open === item.id ? null : item.id)} />
                {open === item.id && results?.run === item.id && (
                  <ol className="cx-subpanel mt-2 cx-knowledge-results">
                    {results.items.map((result, index) => <Result key={index} result={result} />)}
                  </ol>
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

function Run({ run, open, onToggle }: { run: KnowledgeTestRun; open: boolean; onToggle: () => void }) {
  const { t, i18n } = useTranslation();
  const date = formatDateTime(run.startedAtUtc, i18n.language);
  return (
    <>
      <button type="button" className="btn btn-link p-0 text-start" aria-expanded={open} aria-label={t('knowledge.tests.showNamed', { date })} onClick={onToggle}>{date}</button>{' '}
      <strong>{t('knowledge.tests.summary', { right: run.right, total: run.total })}</strong>
      <div className="cx-muted small text-break">
        {run.model} · {t('knowledge.tests.sources', { count: run.sources })}
        {run.state === 'stopped' && <> · {t('knowledge.tests.stopped', { asked: run.asked, total: run.total })}</>}
      </div>
      {run.error && <div className="text-danger small">{t(`errors.${run.error}`, { defaultValue: t('errors.unexpected') })}</div>}
    </>
  );
}

function Result({ result }: { result: KnowledgeTestResult }) {
  const { t } = useTranslation();
  const verdict = (of: KnowledgeTestResult['verdict']) => t(`knowledge.tests.verdicts.${of}`);
  return (
    <li className="text-break">
      <strong>{result.question}</strong>
      <div>
        <span className={result.verdict === 'right' ? 'cx-knowledge-right' : result.verdict === 'waiting' ? 'cx-muted' : 'text-danger'}>{verdict(result.verdict)}</span>
        {result.before && result.before !== result.verdict && result.verdict !== 'waiting' && <span className="cx-muted"> ({t('knowledge.tests.before', { verdict: verdict(result.before) })})</span>}
      </div>
      <div className="small">
        <div className="cx-muted">{result.expected ? t('knowledge.tests.expects', { text: result.expected }) : t('knowledge.tests.none')}</div>
        {result.erased ? <div>{t('knowledge.tests.erased')}</div> : result.answer && <div className="cx-knowledge-answer">{t('knowledge.tests.answer', { text: result.answer })}</div>}
        {result.reason && <div className="cx-muted">{result.reason}</div>}
        {result.error && <div className="cx-muted">{t(`errors.${result.error}`, { defaultValue: t('errors.unexpected') })}</div>}
      </div>
    </li>
  );
}

function Fields({ question, expected, onChange }: { question: string; expected: string; onChange: (question: string, expected: string) => void }) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <>
      <div className="mb-3">
        <label htmlFor={`${id}-question`} className="form-label">{t('knowledge.tests.question')}</label>
        <textarea id={`${id}-question`} className="form-control" rows={2} maxLength={1000} value={question} onChange={(e) => onChange(e.target.value, expected)} />
      </div>
      <div className="mb-3">
        <label htmlFor={`${id}-expected`} className="form-label">{t('knowledge.tests.expected')}</label>
        <textarea id={`${id}-expected`} className="form-control" rows={2} maxLength={2000} value={expected} aria-describedby={`${id}-hint`} onChange={(e) => onChange(question, e.target.value)} />
        <div id={`${id}-hint`} className="form-text">{t('knowledge.tests.expectedHint')}</div>
      </div>
    </>
  );
}
