import { useTranslation } from 'react-i18next';
import { FormAlert } from '../../shared/components/Field';
import type { NavIconName } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './adminApi';
import { Banner, Footnote, IconTile, Loading, PageHead, Panel, Status, useLoad, type Tone } from './ui';

type Area = api.ProtectionItem['area'];

const groups: { key: 'connections' | 'data'; areas: Area[] }[] = [
  { key: 'connections', areas: ['browser', 'https_only', 'database', 'email', 'redis'] },
  { key: 'data', areas: ['secrets', 'files', 'disk', 'backups'] },
];
const icons: Record<Area, NavIconName> = {
  browser: 'door', https_only: 'shield', database: 'database', email: 'at', redis: 'layers',
  secrets: 'lock', files: 'folder', disk: 'database', backups: 'clock',
};
const tones: Record<api.ProtectionItem['state'], Tone> = { protected: 'good', attention: 'warn', check: 'neutral' };

/** Phase 162: which connections and stored data are protected, which are not, and what to do about it. */
export function ProtectionPage() {
  const { t } = useTranslation();
  const { data, error } = useLoad(api.getProtection, []);
  const open = data?.items.filter((item) => item.state === 'attention').length ?? 0;
  return (
    <section aria-labelledby="admin-protection-title">
      <PageHead id="admin-protection-title" title={t('admin.protection.title')} subtitle={t('admin.protection.subtitle')} />
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {!data ? (error === null && <Loading />) : (
        <div className="cx-adm-stack">
          {open > 0 && <Banner tone="warn" title={t('admin.protection.open', { count: open })}>{t('admin.protection.openText')}</Banner>}
          {groups.map((group) => (
            <Panel key={group.key} title={t(`admin.protection.groups.${group.key}`)}>
              <ul className="cx-adm-rows">
                {data.items.filter((item) => group.areas.includes(item.area)).map((item) => (
                  <li key={item.area} className="cx-adm-row is-wrapping">
                    <IconTile icon={icons[item.area]} tone="neutral" />
                    <span className="cx-adm-row-copy">
                      <strong>{t(`admin.protection.areas.${item.area}`)}</strong>
                      <small>
                        {t(`admin.protection.reasons.${item.area}.${item.reason}`, { count: item.days ?? 0 })}
                        {item.serverKeyId && ` ${t('admin.protection.serverKey', { id: item.serverKeyId })}`}
                      </small>
                    </span>
                    <Status tone={tones[item.state]}>{t(`admin.protection.states.${item.state}`)}</Status>
                  </li>
                ))}
              </ul>
            </Panel>
          ))}
          <Footnote>{t('admin.protection.footnote')}</Footnote>
        </div>
      )}
    </section>
  );
}
