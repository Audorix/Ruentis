import { useEffect } from 'react';
import { watchServer } from './watchServer';
import { isSignedIn, useServers } from './servers';

/** Keeps the signed-in servers that are not on the screen connected (Phase 128). */
export function OtherServers() {
  const { current, servers } = useServers();
  return servers.filter((s) => s.address !== current && isSignedIn(s)).map((s) => <Other key={`${s.address}|${s.person!.id}`} server={s.address} userId={s.person!.id} />);
}

function Other({ server, userId }: { server: string; userId: string }) {
  useEffect(() => watchServer(server, userId), [server, userId]);
  return null;
}
