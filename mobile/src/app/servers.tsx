import { router, Stack } from 'expo-router';
import { useEffect, useReducer } from 'react';
import { Alert, Pressable, ScrollView, Text, View } from 'react-native';
import { unsentOn } from '@/accounts';
import { OutlineButton } from '@/components';
import { t } from '@/i18n';
import { shownServer } from '@/serverLink';
import { isSignedIn, maxServers, useServers, type SavedServer } from '@/servers';
import { showServer, toStart } from '@/showServer';
import { removeServer } from '@/signingOut';
import { usePalette } from '@/theme';
import { useUnreadCounts } from '@/unread';

const unsentCount = (s: SavedServer) => (s.person ? unsentOn(s.address, s.person.id).store.allOutbox().length : 0);

/** Phase 128: the servers this phone uses. Tapping one shows its chats; the others stay signed in. */
export default function ServersScreen() {
  const { current, servers } = useServers();
  const counts = useUnreadCounts();
  const palette = usePalette();
  // Waiting messages of every server go out while this page is open.
  const [, changed] = useReducer((n: number) => n + 1, 0);
  useEffect(() => {
    const offs = servers.flatMap((s) => (s.person ? [unsentOn(s.address, s.person.id).store.subscribe(changed)] : []));
    return () => offs.forEach((off) => off());
  }, [servers]);

  const remove = (s: SavedServer) => {
    const waiting = unsentCount(s);
    const text = [isSignedIn(s) ? t.servers.removeSignedIn : t.servers.removeSignedOut, waiting > 0 && t.servers.removeUnsent(waiting)].filter(Boolean).join(' ');
    Alert.alert(t.servers.removeTitle(shownServer(s.address)), text, [
      { text: t.cancel, style: 'cancel' },
      {
        text: t.servers.remove,
        style: 'destructive',
        onPress: () => {
          removeServer(s.address);
          if (s.address === current) toStart();
        },
      },
    ]);
  };

  return (
    <ScrollView contentContainerStyle={{ padding: 16, gap: 12 }}>
      <Stack.Screen options={{ title: t.servers.title }} />
      <Text style={{ color: palette.muted }}>{t.servers.help}</Text>
      {servers.map((s) => {
        const open = s.address === current;
        const waiting = unsentCount(s);
        const unread = counts[s.address] ?? 0;
        const name = shownServer(s.address);
        const lines = [
          s.person && !s.ended ? s.person.name : s.ended ? t.servers.ended : t.servers.signedOut,
          unread > 0 && t.unreadCount(unread),
          waiting > 0 && t.unsentCount(waiting),
        ].filter(Boolean);
        return (
          <View key={s.address} style={{ flexDirection: 'row', alignItems: 'center', borderRadius: 12, borderWidth: 1, borderColor: open ? palette.primary : palette.border, backgroundColor: palette.surface }}>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={[name, open && t.servers.open, ...lines].filter(Boolean).join(', ')}
              accessibilityState={{ selected: open }}
              onPress={() => showServer(s.address)}
              style={({ pressed }) => ({ flex: 1, minWidth: 0, gap: 2, padding: 14, opacity: pressed ? 0.7 : 1 })}
            >
              <Text style={{ color: palette.text, fontSize: 16, fontWeight: '600' }}>{name}</Text>
              <Text style={{ color: palette.muted }}>{lines.join(' · ')}</Text>
              {open && <Text style={{ color: palette.primary, fontWeight: '600' }}>{t.servers.open}</Text>}
            </Pressable>
            <Pressable accessibilityRole="button" accessibilityLabel={t.servers.removeLabel(name)} onPress={() => remove(s)} style={{ padding: 14 }}>
              <Text style={{ color: palette.danger, fontWeight: '600' }}>{t.servers.remove}</Text>
            </Pressable>
          </View>
        );
      })}
      {servers.length < maxServers ? (
        <OutlineButton title={t.servers.add} onPress={() => router.push('/server')} />
      ) : (
        <Text style={{ color: palette.muted }}>{t.servers.full(maxServers)}</Text>
      )}
    </ScrollView>
  );
}
