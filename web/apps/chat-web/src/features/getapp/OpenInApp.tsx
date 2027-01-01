import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation } from '../../app/router';
import { currentLanguage } from '../../i18n/i18n';
import { appLink } from './appLink';
import { offeredPlace, stayInBrowser } from './appOffer';

/** Phase 129: offers the app for the message or invitation a link led to. */
export function OpenInApp() {
  const { t } = useTranslation();
  useLocation(); // gone with the page the link led to
  const [closed, setClosed] = useState(false);
  const place = offeredPlace();
  if (closed || !place) return null;
  return (
    <section className="cx-two-step-notice cx-open-in-app" aria-label={t('getApp.open')}>
      <p className="mb-0">{t('getApp.offer')}</p>
      <a className="btn btn-sm btn-primary" href={appLink(window.location.origin, currentLanguage(), place)}>{t('getApp.open')}</a>
      <button type="button" className="btn btn-sm btn-link" onClick={() => {
        stayInBrowser();
        setClosed(true);
      }}>{t('getApp.stay')}</button>
    </section>
  );
}
