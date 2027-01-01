import { t } from './i18n';
import { shownServer } from './serverLink';
import { maxServers, servers } from './servers';

/** Why a server cannot join the list, or null. One that is in it is only opened. */
export function cannotAdd(address: string): string | null {
  if (servers.find(address)) return null;
  const same = servers.sameName(address);
  if (same) return t.servers.sameName(shownServer(same.address));
  return servers.current().servers.filter((s) => s.used).length >= maxServers ? t.servers.full(maxServers) : null;
}
