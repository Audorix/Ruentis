import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { formatBytes } from '../attachments/Attachments';
import * as api from './adminApi';
import { Banner, Panel, Status } from './ui';

/** Phase 87: when backups were last reported, and whether one was restored and checked. */
export function RecoveryPanel() {
  const { t, i18n } = useTranslation();
  const [data, setData] = useState<api.RecoveryStatus | null>(null);
  useEffect(() => {
    let current = true;
    api.getRecovery().then((value) => current && setData(value), () => undefined);
    return () => {
      current = false;
    };
  }, []);
  if (!data) return null;

  const when = (at: string) => new Date(at).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' });
  const check = data.lastRestoreCheck;
  const problem = [data.database, data.files].some((b) => b.state === 'failed' || b.state === 'overdue');
  const backup = (part: 'database' | 'files') => {
    const status = data[part];
    return (
      <>
        <dt>{t(`admin.recovery.${part}`)}</dt>
        <dd>
          <Status tone={status.state === 'good' ? 'good' : status.state === 'unknown' ? 'neutral' : 'warn'}>{t(`admin.recovery.states.${status.state}`)}</Status>
          {status.lastGoodAtUtc && <span className="cx-muted d-block">{t('admin.recovery.lastGood', { when: when(status.lastGoodAtUtc) })}</span>}
          {status.state === 'failed' && status.note && <span className="cx-muted d-block">{status.note}</span>}
        </dd>
      </>
    );
  };

  return (
    <Panel title={t('admin.recovery.title')} subtitle={t('admin.recovery.subtitle')}>
      <dl className="cx-adm-facts is-wide">
        {backup('database')}
        {backup('files')}
        <dt>{t('admin.recovery.restore')}</dt>
        <dd>
          <Status tone={!check ? 'neutral' : check.succeeded ? 'good' : 'warn'}>
            {check ? t(check.succeeded ? 'admin.recovery.restoreGood' : 'admin.recovery.restoreBad', { when: when(check.checkedAtUtc) }) : t('admin.recovery.states.unknown')}
          </Status>
          {check && (
            <span className="cx-muted d-block">
              {t('admin.recovery.contents', { messages: check.messages.toLocaleString(i18n.language), files: check.files.toLocaleString(i18n.language), size: formatBytes(check.fileBytes, i18n.language) })}
              {check.dataUntilUtc && ` ${t('admin.recovery.dataUntil', { when: when(check.dataUntilUtc) })}`}
              {check.filesElsewhere > 0 && ` ${t('admin.recovery.elsewhere', { count: check.filesElsewhere })}`}
            </span>
          )}
          {check && check.problems.length > 0 && (
            <ul className="mb-0 ps-3">
              {check.problems.map((p) => <li key={p.code}>{t(`admin.recovery.problems.${p.code}`)}: {p.count.toLocaleString(i18n.language)}</li>)}
            </ul>
          )}
        </dd>
      </dl>
      {problem && (
        <div className="cx-adm-panel-body">
          <Banner tone="warn" title={t('admin.recovery.warningTitle')}>{t('admin.recovery.warningText', { hours: Math.round(data.maxAgeHours) })}</Banner>
        </div>
      )}
    </Panel>
  );
}
