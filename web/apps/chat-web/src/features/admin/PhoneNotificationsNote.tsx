import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { formatDateTime } from '../../shared/format';
import * as api from './adminApi';
import { Banner, Status, useLoad } from './ui';

const refreshMs = 5000;

/** Under the choice how phones get notifications (Phase 126): what goes where, and whether it works. */
export function PhoneNotificationsNote({ choice, saved }: { choice: string; saved: string }) {
  const { t, i18n } = useTranslation();
  const { data, setData } = useLoad(api.getPhoneNotifications, [saved]);
  const known = data?.delivery === saved ? data : null;
  const registering = !!known && known.delivery === 'gateway' && known.pushEnabled && !known.serverId && !known.problem;

  // The server registers on its own, a few seconds after the choice was saved.
  useEffect(() => {
    if (!registering) return;
    const timer = setInterval(() => void api.getPhoneNotifications().then(setData, () => undefined), refreshMs);
    return () => clearInterval(timer);
  }, [registering, setData]);

  const text = (key: string, values: Record<string, unknown> = {}) => t(`admin.settings.phones.${key}`, values);
  const state = () => {
    if (!known || choice !== saved || saved === 'off') return null;
    if (!known.pushEnabled) return <Status tone="neutral">{text('pushOff')}</Status>;
    if (saved === 'own') {
      return known.ownPlatforms.length === 0
        ? <Status tone="warn">{text('noCredentials')}</Status>
        : <Status tone="good">{text('credentials', { platforms: known.ownPlatforms.map((p) => text(p)).join(', ') })}</Status>;
    }
    if (known.problem) return <Banner tone="warn">{t(`admin.settings.phones.problems.${known.problem}`, { defaultValue: text('problems.gateway_unreachable') })}</Banner>;
    if (!known.serverId) return <Status tone="info">{text('registering')}</Status>;
    return <Status tone="good">{known.lastSentAtUtc ? text('lastSent', { date: formatDateTime(known.lastSentAtUtc, i18n.language) }) : text('registered')}</Status>;
  };

  return (
    <div className="cx-adm-phones" role="status">
      <p>{text(choice)}</p>
      {state()}
      {known && choice === saved && saved !== 'off' && (
        <p>
          {text('count', { android: known.androidPhones, ios: known.iosPhones })}
          {saved === 'gateway' && known.oldApps > 0 && <> {text('oldApps', { count: known.oldApps })}</>}
          {saved === 'gateway' && known.serverId && <> {text('server', { id: known.serverId })}</>}
        </p>
      )}
    </div>
  );
}
