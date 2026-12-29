import { lazy, Suspense, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { loadTextSections } from '../../i18n/i18n';
import type { UserSummary } from '../../shared/api/contracts';
import { useNotifications } from '../notifications/NotificationsContext';
import type { ReportTarget } from './ReportDialog';

/** The parts of reporting and blocking that other pages use (Phase 131); the dialog loads when it is opened. */

const ReportDialog = lazy(async () => ({ default: (await Promise.all([import('./ReportDialog'), loadTextSections('moderation', 'pages')]))[0].ReportDialog }));

/** Reviewing reports: for one organization, or for the installation. */
export const ReportsPanel = lazy(async () => ({ default: (await Promise.all([import('./ReportsPanel'), loadTextSections('moderation', 'pages')]))[0].ReportsPanel }));

/** <c>const [report, dialog] = useReport()</c>; render <c>{dialog}</c> and call <c>report(target)</c>. */
export function useReport(): [(target: ReportTarget) => void, ReactNode] {
  const [target, setTarget] = useState<ReportTarget | null>(null);
  // In the body, so no menu, drawer or scrolling list clips it.
  const dialog = target ? createPortal(<Suspense fallback={null}><ReportDialog target={target} onClose={() => setTarget(null)} /></Suspense>, document.body) : null;
  return [setTarget, dialog];
}

/**
 * Whether a message is hidden because its author is somebody you blocked. In groups and channels
 * only: a direct chat with them stays readable (owner decision).
 */
export function useIsHidden(applies: boolean): (author: Pick<UserSummary, 'id'> | null | undefined) => boolean {
  const { blocked } = useNotifications();
  return (author) => applies && !!author && blocked.has(author.id);
}

/** Stands in for a message of a person you blocked, with a way to show this one. */
export function HiddenMessage({ onShow }: { onShow: () => void }) {
  const { t } = useTranslation();
  return (
    <p className="cx-message-body cx-muted">
      <em>{t('reporting.hidden')}</em>
      <button type="button" className="btn btn-sm btn-link p-0 ms-2 align-baseline" onClick={onShow}>{t('reporting.show')}</button>
    </p>
  );
}
