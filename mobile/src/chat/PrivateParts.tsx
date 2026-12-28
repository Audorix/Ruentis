import { type ReactNode } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { StatusBar } from 'expo-status-bar';
import type { UserSummary } from '@contracts';
import { CopyrightNotice } from '@/components';
import { Face } from '@/Face';
import { fill, privateTexts, t } from '@/i18n';
import { useSession } from '@/session';
import { PaletteContext, privatePalette as colors } from '@/theme';

/** The same dark look as on the web, in light and dark mode: nobody should take it for a normal chat. */
export const privateHeader = {
  headerStyle: { backgroundColor: colors.bg },
  headerTintColor: colors.text,
  contentStyle: { backgroundColor: colors.bg },
} as const;

export function PrivatePage({ children, scroll = true }: { children: ReactNode; scroll?: boolean }) {
  const { brandingRemoved } = useSession();
  return (
    <PaletteContext.Provider value={colors}>
      <StatusBar style="light" />
      <SafeAreaView edges={['bottom', 'left', 'right']} style={{ flex: 1, backgroundColor: colors.bg }}>
        {scroll ? (
          <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 14 }}>
            {children}
          </ScrollView>
        ) : (
          children
        )}
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </PaletteContext.Provider>
  );
}

export const styles = StyleSheet.create({
  title: { color: colors.text, fontSize: 20, fontWeight: '700' },
  text: { color: colors.text, fontSize: 15, lineHeight: 21 },
  muted: { color: colors.muted, fontSize: 14, lineHeight: 20 },
  card: { padding: 12, gap: 10, borderRadius: 12, borderWidth: 1, borderColor: colors.border, backgroundColor: colors.surface },
});

export function PrivatePerson({ user, status }: { user: UserSummary; status: string }) {
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}>
      <Face user={user} size={48} />
      <View style={{ flex: 1, minWidth: 0 }}>
        <Text numberOfLines={1} style={[styles.text, { fontSize: 17, fontWeight: '600' }]}>
          {user.displayName}
        </Text>
        <Text style={styles.muted}>{status}</Text>
      </View>
    </View>
  );
}

/** What a private chat is and how long it lasts, before anybody agrees to it. */
export function PrivateRules({ initiator }: { /** Who started it; null when it was you. */ initiator: string | null }) {
  const { rules } = privateTexts;
  const named = (text: string) => fill(text, { name: initiator ?? '' });
  const items = [
    [rules.memoryTitle, rules.memory],
    initiator === null ? [rules.lifetimeMineTitle, rules.lifetimeMine] : [named(rules.lifetimeTheirsTitle), named(rules.lifetimeTheirs)],
    [rules.filesTitle, rules.files],
    initiator === null ? [t.privateChat.thisPhone, rules.devicesMine] : [rules.devicesTheirsTitle, rules.devicesTheirs],
  ];
  return (
    <View style={styles.card}>
      {items.map(([title, text]) => (
        <View key={title} accessible>
          <Text style={[styles.text, { fontWeight: '600' }]}>{title}</Text>
          <Text style={styles.muted}>{text}</Text>
        </View>
      ))}
      <Text style={styles.muted}>ⓘ {rules.screenshots}</Text>
    </View>
  );
}
