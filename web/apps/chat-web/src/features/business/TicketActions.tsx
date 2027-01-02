import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TicketActionResponse } from '../../shared/api/contracts';
import { formatDateTime } from '../../shared/format';
import { useRealtime } from '../realtime/RealtimeContext';
import * as api from './ticketsApi';

/** Many cases can change at once; the list is read again only when it is quiet for a moment. */
const settleMs = 1500;

/** Phase 103: tickets and updates that were approved and have not arrived yet. Nothing is shown when there are none. */
export function TicketActions({ organizationId, onOpen }: { organizationId: string; onOpen: (conversationId: string, caseNumber: number | null) => void }) {
  const { t, i18n } = useTranslation();
  const { client } = useRealtime();
  const [actions, setActions] = useState<TicketActionResponse[]>([]);

  const load = useCallback(() => api.listTicketActions(organizationId).then(setActions, () => undefined), [organizationId]);
  useEffect(() => {
    void load();
  }, [load]);
  useEffect(() => {
    let timer: number | undefined;
    const off = client?.onConversationUpdated(() => {
      window.clearTimeout(timer);
      timer = window.setTimeout(() => void load(), settleMs);
    });
    return () => {
      window.clearTimeout(timer);
      off?.();
    };
  }, [client, load]);

  if (actions.length === 0) return null;
  return (
    <div className="cx-support-agents cx-support-topics cx-ticket-actions">
      <details className="cx-support-agents-panel">
        <summary>{t('tickets.actions.button', { count: actions.length })}</summary>
        <div className="cx-support-agents-list" role="region" aria-label={t('tickets.actions.title')}>
          <p className="cx-muted small">{t('tickets.actions.hint')}</p>
          <ul className="list-unstyled cx-support-topics-list mb-0">
            {actions.map((action) => {
              const reason = action.error ? t(`errors.${action.error}`) : '';
              return (
                <li key={`${action.conversationId}-${action.kind}`}>
                  <button type="button" className="btn btn-link btn-sm p-0 text-start"
                    onClick={(event) => {
                      event.currentTarget.closest('details')?.removeAttribute('open'); // It would cover the case.
                      onOpen(action.conversationId, action.caseNumber);
                    }}>
                    {t('tickets.actions.case', { number: action.caseNumber ?? '' })} · {t(`tickets.actions.${action.kind}`)}
                  </button>
                  <div className="small">
                    {!action.error ? t('tickets.actions.running')
                      : action.nextAttemptAtUtc ? t('tickets.actions.next', { reason, when: formatDateTime(action.nextAttemptAtUtc, i18n.language) })
                      : t('tickets.actions.failed', { reason })}
                  </div>
                  <div className="cx-muted small">
                    {action.approvedBy ? `${t('tickets.approvedBy', { name: action.approvedBy })} · ` : ''}{formatDateTime(action.approvedAtUtc, i18n.language)}
                  </div>
                </li>
              );
            })}
          </ul>
        </div>
      </details>
    </div>
  );
}
