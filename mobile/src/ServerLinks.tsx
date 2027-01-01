import { Pressable, Text, View } from 'react-native';
import { router } from 'expo-router';
import { LinkButton } from './components';
import { t } from './i18n';
import { shownServer } from './serverLink';
import { useServers } from './servers';
import { showServer } from './showServer';
import { usePalette } from './theme';
import { useUnreadCounts } from './unread';

/** Above the chats when the phone knows several servers: which one this is, and whether the others have something new. */
export function ServerBar({ open = router.push }: { open?: (href: '/servers') => void }) {
  const { current, servers } = useServers();
  const counts = useUnreadCounts();
  const palette = usePalette();
  if (servers.length < 2 || !current) return null;
  const elsewhere = servers.reduce((sum, s) => (s.address === current ? sum : sum + (counts[s.address] ?? 0)), 0);
  const name = shownServer(current);
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={[name, elsewhere > 0 && t.servers.elsewhere(elsewhere), t.servers.switch].filter(Boolean).join(', ')}
      onPress={() => open('/servers')}
      style={({ pressed }) => ({ flexDirection: 'row', alignItems: 'center', gap: 8, paddingHorizontal: 16, paddingVertical: 10, borderBottomWidth: 1, borderBottomColor: palette.border, backgroundColor: palette.surface, opacity: pressed ? 0.7 : 1 })}
    >
      <Text numberOfLines={1} style={{ flex: 1, color: palette.text, fontWeight: '600' }}>{name}</Text>
      {elsewhere > 0 && <Text style={{ color: palette.primary, fontWeight: '600' }}>{t.servers.elsewhere(elsewhere)}</Text>}
      <Text style={{ color: palette.primary, fontWeight: '600' }}>{t.servers.switch}</Text>
    </Pressable>
  );
}

/** On a page that stops one server: the way to the others. */
export function OtherServerLinks() {
  const { current, servers } = useServers();
  const others = servers.filter((s) => s.address !== current);
  if (others.length === 0) return null;
  return (
    <View>
      {others.map((s) => (
        <LinkButton key={s.address} title={t.servers.show(shownServer(s.address))} onPress={() => showServer(s.address)} />
      ))}
    </View>
  );
}
