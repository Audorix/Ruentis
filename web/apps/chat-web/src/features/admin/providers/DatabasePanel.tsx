import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { NavIcon } from '../../../shared/components/NavIcon';
import { IconTile } from '../ui';

/** The database: chosen at setup and kept in the settings file; the page loading is the connection check. */
export function DatabasePanel({ provider }: { provider: string }) {
  const { t, i18n } = useTranslation();
  const [checkedAt] = useState(() => new Date());
  return (
    <div className="cx-adm-detail-body">
      <section className="cx-adm-section">
        <h3>{t('admin.providers.connection')}</h3>
        <div className="cx-adm-fields">
          <div className="cx-adm-field">
            <label className="form-label" htmlFor="provider-database-current">{t('admin.providers.currentProvider')}</label>
            <input id="provider-database-current" className="form-control" value={provider} readOnly disabled />
          </div>
          <div className="cx-adm-field">
            <label className="form-label" htmlFor="provider-database-connection">{t('admin.providers.connectionValue')}</label>
            <div className="cx-secret-field">
              <NavIcon name="lock" size={18} />
              <input id="provider-database-connection" className="form-control" value="••••••••••••••••" readOnly disabled />
            </div>
            <p className="form-text">{t('admin.providers.hidden')}</p>
          </div>
        </div>
        <p className="cx-adm-note">{t('admin.providers.databaseSetup')}</p>
      </section>
      <section className="cx-adm-section">
        <h3>{t('admin.providers.connectionCheck')}</h3>
        <div className="cx-adm-tile">
          <IconTile icon="check" tone="good" />
          <div>
            <strong>{t('admin.providers.databaseAnswered')}</strong>
            <p>{t('admin.providers.databaseAnsweredText')}</p>
            <p>{t('admin.providers.lastChecked')} {checkedAt.toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' })}</p>
          </div>
        </div>
      </section>
    </div>
  );
}
