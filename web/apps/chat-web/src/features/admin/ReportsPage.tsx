import { Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { ReportsPanel } from '../moderation/reporting';
import { Loading, PageHead } from './ui';

/** The moderation queue of the installation; the panel itself is shared with the organization pages. */
export function ReportsPage() {
  const { t } = useTranslation();
  return (
    <section className="cx-adm-reports" aria-labelledby="admin-reports-title">
      <PageHead id="admin-reports-title" title={t('admin.tabs.reports')} subtitle={t('admin.reportsPage.subtitle')} />
      <Suspense fallback={<Loading />}><ReportsPanel organizationId={null} /></Suspense>
    </section>
  );
}
