import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FormAlert } from '../../../shared/components/Field';
import { formatBytes } from '../../attachments/Attachments';
import { errorMessage } from '../../auth/errors';
import * as api from '../adminApi';

/** Copying attachments to another storage: a check first, then copy jobs with switch, rollback and clean-up. */
export function StorageMigration({ canManage, activeProvider }: { canManage: boolean; activeProvider: string }) {
  const { t, i18n } = useTranslation();
  const [source, setSource] = useState(activeProvider);
  const [destination, setDestination] = useState(activeProvider === 'Local' ? 'S3' : 'Local');
  const [report, setReport] = useState<api.StorageMigrationDryRun | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [jobs, setJobs] = useState<api.StorageMigrationJob[]>([]);
  const [jobBusy, setJobBusy] = useState<string | null>(null);
  const providers = ['Local', 'S3', 'AzureBlob'];
  useEffect(() => { setSource(activeProvider); }, [activeProvider]);
  useEffect(() => {
    let alive = true;
    const refresh = async () => { try { const current = await api.getStorageMigrations(); if (alive) setJobs(current); } catch { /* the page still works if migration history is temporarily unavailable */ } };
    void refresh();
    const timer = window.setInterval(() => void refresh(), 3000);
    return () => { alive = false; window.clearInterval(timer); };
  }, []);
  const run = async () => {
    setBusy(true); setError(null); setReport(null);
    try { setReport(await api.dryRunStorageMigration(source, destination)); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setBusy(false); }
  };
  const start = async () => {
    setJobBusy('start'); setError(null);
    try { await api.startStorageMigration(source, destination); setJobs(await api.getStorageMigrations()); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  const setPaused = async (job: api.StorageMigrationJob) => {
    setJobBusy(job.id); setError(null);
    try {
      if (job.state === 'Paused') await api.resumeStorageMigration(job.id);
      else await api.pauseStorageMigration(job.id);
      setJobs(await api.getStorageMigrations());
    } catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  const cutover = async (job: api.StorageMigrationJob) => {
    if (!window.confirm(t('admin.providers.migration.confirmCutover'))) return;
    setJobBusy(job.id); setError(null);
    try { await api.cutoverStorageMigration(job.id); setJobs(await api.getStorageMigrations()); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  const startReverseCopy = async (job: api.StorageMigrationJob) => {
    setJobBusy(job.id); setError(null);
    try { await api.startStorageMigration(job.destinationProvider, job.sourceProvider); setJobs(await api.getStorageMigrations()); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  const rollback = async (job: api.StorageMigrationJob, reverse: api.StorageMigrationJob) => {
    if (!window.confirm(t('admin.providers.migration.confirmRollback'))) return;
    setJobBusy(job.id); setError(null);
    try { await api.rollbackStorageMigration(job.id, reverse.id); setJobs(await api.getStorageMigrations()); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  const cleanUpSource = async (job: api.StorageMigrationJob) => {
    if (!window.confirm(t('admin.providers.migration.confirmSourceCleanup', { provider: job.sourceProvider }))) return;
    setJobBusy(job.id); setError(null);
    try { await api.cleanUpStorageMigrationSource(job.id); setJobs(await api.getStorageMigrations()); }
    catch (cause) { setError(errorMessage(cause, t)); }
    finally { setJobBusy(null); }
  };
  return (
    <section className="cx-adm-migration" aria-labelledby="storage-migration-preview-title">
      <h3 id="storage-migration-preview-title">{t('admin.providers.migration.title')}</h3>
      <p className="cx-muted">{t('admin.providers.migration.description')}</p>
      <div className="cx-adm-migration-form">
        <label className="cx-adm-field-label">{t('admin.providers.migration.source')}
          <select className="form-select" value={source} onChange={event => {
            const value = event.target.value;
            setSource(value);
            if (destination === value) setDestination(providers.find(provider => provider !== value)!);
          }}>{providers.map(provider => <option key={provider}>{provider}</option>)}</select>
        </label>
        <label className="cx-adm-field-label">{t('admin.providers.migration.destination')}
          <select className="form-select" value={destination} onChange={event => setDestination(event.target.value)}>{providers.filter(provider => provider !== source).map(provider => <option key={provider}>{provider}</option>)}</select>
        </label>
        <button type="button" className="btn btn-primary" disabled={!canManage || busy} onClick={() => void run()}>
          {busy ? t('admin.providers.migration.running') : t('admin.providers.migration.run')}
        </button>
      </div>
      {error && <FormAlert tone="danger">{error}</FormAlert>}
      {report && <div className="cx-adm-migration-report" aria-live="polite">
        <h4>{t('admin.providers.migration.reportTitle')}</h4>
        <p>{t('admin.providers.migration.summary', { count: report.totalFiles, bytes: formatBytes(report.totalBytes, i18n.language) })}</p>
        <p className="cx-muted">{t('admin.providers.migration.destinationCheck', { state: t(`admin.providers.migration.${report.destinationReachable ? 'reachable' : 'unreachable'}`) })}</p>
        {report.blockers.length > 0 && <div role="alert"><strong>{t('admin.providers.migration.blockers')}</strong><ul>{report.blockers.map((blocker, index) => <li key={`${blocker}-${index}`}>{blocker}</li>)}</ul></div>}
        {report.warnings.length > 0 && <ul className="cx-muted">{report.warnings.map(warning => <li key={warning}>{warning}</li>)}</ul>}
        <ul>{report.files.map(file => <li key={file.id}><code>{file.fileName}</code> — {formatBytes(file.size, i18n.language)}{file.blockers.length > 0 && <strong> ({file.blockers.join(', ')})</strong>}</li>)}</ul>
        {report.filesTruncated && <p className="cx-muted">{t('admin.providers.migration.truncated')}</p>}
        <button type="button" className="btn btn-primary" disabled={!canManage || busy || jobBusy !== null || report.blockers.length > 0} onClick={() => void start()}>
          {jobBusy === 'start' ? t('admin.providers.migration.starting') : t('admin.providers.migration.startCopy')}
        </button>
      </div>}
      <div className="cx-adm-migration-jobs" aria-live="polite">
        <h4>{t('admin.providers.migration.jobs')}</h4>
        {jobs.length === 0 ? <p className="cx-muted">{t('admin.providers.migration.noJobs')}</p> : jobs.map(job => {
          const reverse = jobs.find(candidate => candidate.sourceProvider === job.destinationProvider
            && candidate.destinationProvider === job.sourceProvider && candidate.id !== job.id);
          return (
          <article className="cx-adm-migration-job" key={job.id}>
            <div><strong>{job.sourceProvider} → {job.destinationProvider}</strong><span className="cx-adm-pill">{job.state}</span></div>
            <p className="cx-muted">{t('admin.providers.migration.progress', { copied: job.copiedFiles, total: job.totalFiles, failed: job.failedFiles, skipped: job.skippedFiles })}</p>
            {(job.failedItems?.length ?? 0) > 0 && <details className="cx-adm-migration-failures">
              <summary className="text-warning small">{t('admin.providers.migration.failedItems', { count: job.failedFiles })}</summary>
              <ul className="small">{job.failedItems!.map(item => <li key={item.attachmentId}><code>{item.fileName}</code> — {formatBytes(item.size, i18n.language)}{item.error && <span className="cx-muted"> · {item.error}</span>}</li>)}</ul>
              {job.failedFiles > job.failedItems!.length && <p className="cx-muted small">{t('admin.providers.migration.failedMore', { count: job.failedFiles - job.failedItems!.length })}</p>}
              <p className="cx-muted small">{t('admin.providers.migration.failedStayAtSource', { provider: job.sourceProvider })}</p>
            </details>}
            {(job.state === 'Queued' || job.state === 'Running' || job.state === 'Paused') && <button type="button" className="btn btn-outline-secondary btn-sm" disabled={!canManage || jobBusy !== null} onClick={() => void setPaused(job)}>{jobBusy === job.id ? '…' : job.state === 'Paused' ? t('admin.providers.migration.resume') : t('admin.providers.migration.pause')}</button>}
            {job.state === 'Completed' && job.sourceProvider === activeProvider && <button type="button" className="btn btn-primary btn-sm" disabled={!canManage || jobBusy !== null} onClick={() => void cutover(job)}>{jobBusy === job.id ? t('admin.providers.migration.switching') : t('admin.providers.migration.cutover')}</button>}
            {job.state === 'CutoverComplete' && job.destinationProvider === activeProvider && (!reverse || reverse.state === 'Completed' || reverse.state === 'CompletedWithErrors') && <button type="button" className="btn btn-outline-secondary btn-sm" disabled={!canManage || jobBusy !== null} onClick={() => void startReverseCopy(job)}>{jobBusy === job.id ? t('admin.providers.migration.starting') : t(reverse?.state === 'Completed' ? 'admin.providers.migration.refreshRollbackCopy' : 'admin.providers.migration.startRollbackCopy')}</button>}
            {job.state === 'CutoverComplete' && reverse?.state === 'Completed' && <button type="button" className="btn btn-outline-danger btn-sm" disabled={!canManage || jobBusy !== null} onClick={() => void rollback(job, reverse)}>{jobBusy === job.id ? t('admin.providers.migration.switching') : t('admin.providers.migration.rollback')}</button>}
            {(job.state === 'AwaitingRestart' || job.state === 'RollbackAwaitingRestart') && <p className="cx-muted">{t('admin.providers.migration.restartRequired')}</p>}
            {job.state === 'CutoverComplete' && <p className="cx-muted">{t('admin.providers.migration.rollbackInstructions')}</p>}
            {job.state === 'CutoverComplete' && job.destinationProvider === activeProvider && job.sourceCleanupAvailableAtUtc && (() => {
              const availableAt = new Date(job.sourceCleanupAvailableAtUtc);
              const windowOpen = availableAt.getTime() > Date.now();
              const rollbackCopyRunning = reverse !== undefined && (reverse.state === 'Queued' || reverse.state === 'Running' || reverse.state === 'Paused');
              return <>
                <p className="cx-muted">{windowOpen
                  ? t('admin.providers.migration.sourceCleanupFrom', { provider: job.sourceProvider, date: availableAt.toLocaleString(i18n.language) })
                  : t('admin.providers.migration.sourceCleanupReady', { provider: job.sourceProvider })}</p>
                <button type="button" className="btn btn-outline-danger btn-sm" disabled={!canManage || jobBusy !== null || windowOpen || rollbackCopyRunning}
                  onClick={() => void cleanUpSource(job)}>
                  {jobBusy === job.id ? t('admin.providers.migration.sourceCleanupStarting') : t('admin.providers.migration.sourceCleanup', { provider: job.sourceProvider })}
                </button>
              </>;
            })()}
            {(job.state === 'SourceCleanupQueued' || job.state === 'SourceCleaning') && <p className="cx-muted">{t('admin.providers.migration.sourceCleanupRunning', { provider: job.sourceProvider, done: job.sourceDeletedFiles + job.sourceKeptFiles + job.sourceCleanupFailedFiles, total: job.copiedFiles })}</p>}
            {(job.state === 'SourceCleaned' || job.state === 'SourceCleanedWithWarnings') && <p className={job.state === 'SourceCleaned' ? 'cx-muted' : 'text-warning small'}>{t('admin.providers.migration.sourceCleanupDone', { provider: job.sourceProvider, deleted: job.sourceDeletedFiles, kept: job.sourceKeptFiles, failed: job.sourceCleanupFailedFiles })}</p>}
            {job.state === 'Superseded' && <p className="cx-muted">{t('admin.providers.migration.superseded')}</p>}
            {job.lastError && <p className="text-danger small">{job.lastError}</p>}
          </article>
          );
        })}
      </div>
    </section>
  );
}
