import { useTranslation } from 'react-i18next';
import { getInstalledModules, type InstalledModule } from './modules';
import { Panel, Status, useLoad, type Tone } from './ui';

const tones: Record<InstalledModule['state'], Tone> = {
  running: 'good', starting: 'info', needs_database_update: 'warn', database_error: 'bad', failed: 'bad',
};

/** The installed modules and whether they work. A server without modules does not show it. */
export function ModulesPanel() {
  const { t } = useTranslation();
  const { data } = useLoad(getInstalledModules, []);
  if (!data?.length) return null;
  return (
    <Panel title={t('admin.modules.title')} subtitle={t('admin.modules.subtitle')}>
      <ul className="cx-adm-rows">
        {data.map((module, index) => (
          <li key={`${module.id}-${index}`} className="cx-adm-row">
            <span className="cx-adm-row-copy">
              <strong>{module.name}</strong>
              <small>
                {module.version && t('admin.modules.version', { version: module.version })}
                {module.state !== 'running' && module.state !== 'starting' && (
                  <>{module.version && ' · '}{t(`admin.modules.${module.problem ? `problems.${module.problem}` : `hints.${module.state}`}`)}</>
                )}
              </small>
            </span>
            <Status tone={tones[module.state]}>{t(`admin.modules.states.${module.state}`)}</Status>
          </li>
        ))}
      </ul>
    </Panel>
  );
}
