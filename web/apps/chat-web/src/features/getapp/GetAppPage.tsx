import { useTranslation } from 'react-i18next';
import { currentLanguage } from '../../i18n/i18n';
import { QrCode } from '../../shared/components/QrCode';
import { appLink } from './appLink';

/**
 * Setup without typing (Phase 127): a QR code and a link that give the mobile app this server's
 * address. Open to everyone, signed in or not: it says nothing but the address of this page.
 */
export function GetAppPage() {
  const { t } = useTranslation();
  const { origin, protocol } = window.location;
  // As the app shows it.
  const address = origin.replace(/^https:\/\//, '');
  const link = appLink(origin, currentLanguage());
  return (
    <section className="cx-card cx-get-app" aria-labelledby="get-app-title">
      <h1 id="get-app-title" className="cx-page-title">{t('getApp.title')}</h1>
      <p className="cx-muted">{t('getApp.text')}</p>
      {protocol !== 'https:' && <p className="alert alert-warning" role="note">{t('getApp.needsHttps')}</p>}
      <div className="cx-get-app-ways">
        <div className="cx-get-app-scan">
          <h2 className="cx-card-title">{t('getApp.scanTitle')}</h2>
          <QrCode text={link} label={t('getApp.codeLabel', { server: address })} size={220} />
          <p className="mb-0">{t('getApp.scan')}</p>
        </div>
        <div className="cx-get-app-open">
          <h2 className="cx-card-title">{t('getApp.openTitle')}</h2>
          <p>{t('getApp.openText')}</p>
          <a className="btn btn-primary" href={link}>{t('getApp.open')}</a>
        </div>
      </div>
      <p>{t('getApp.confirm')} <strong className="cx-get-app-address">{address}</strong></p>
      <p className="cx-muted mb-0">{t('getApp.without')}</p>
    </section>
  );
}
