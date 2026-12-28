import { Redirect, Stack } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Alert, RefreshControl, ScrollView, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { SessionResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, OutlineButton, SmallButton } from '@/components';
import { accountTexts, errorText, fill, profileTexts, sessionTime, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Where you are signed in, and signing out there (Phase 143). */
export default function DevicesScreen() {
  const { api, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [sessions, setSessions] = useState<SessionResponse[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const list = await knockTwice.sessions(api);
      // This phone first, then by last use.
      setSessions([...list].sort((a, b) => Number(b.current) - Number(a.current) || b.lastSeenAtUtc.localeCompare(a.lastSeenAtUtc)));
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);
  useEffect(() => void load(), [load]);

  if (!user || !api) return <Redirect href="/" />;

  const end = (question: string, action: () => Promise<unknown>) =>
    Alert.alert(question, t.devices.endHint, [
      { text: t.cancel, style: 'cancel' },
      {
        text: accountTexts.sessions.revoke,
        style: 'destructive',
        onPress: () => {
          setBusy(true);
          void (async () => {
            let failed: string | null = null;
            try {
              await action();
            } catch (err) {
              failed = errorText(err);
            }
            await load();
            if (failed) setError(failed);
            setBusy(false);
          })();
        },
      },
    ]);

  const texts = accountTexts.sessions;
  return (
    <ScrollView
      contentContainerStyle={{ padding: 16, gap: 12, paddingBottom: insets.bottom + 16 }}
      refreshControl={<RefreshControl refreshing={false} onRefresh={() => void load()} tintColor={palette.primary} />}
    >
      <Stack.Screen options={{ title: texts.title }} />
      <Text style={{ color: palette.muted, fontSize: 14, lineHeight: 20 }}>{profileTexts.sessionsHint}</Text>
      {error && <ErrorText>{error}</ErrorText>}
      {!sessions && !error && <ActivityIndicator color={palette.primary} />}
      {sessions?.map((session) => {
        // The name was given at the sign-in, by a server that may not have known the app yet.
        const name = session.current ? t.devices.thisApp : session.description;
        return (
          <View key={session.id} style={{ flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 10, borderBottomWidth: 1, borderBottomColor: palette.border }}>
            <View style={{ flex: 1, gap: 2 }}>
              <Text style={{ color: palette.text, fontSize: 16, fontWeight: '600' }}>{name}</Text>
              {session.current && <Text style={{ color: palette.primary, fontWeight: '600' }}>{texts.current}</Text>}
              <Text style={{ color: palette.muted, fontSize: 13 }}>{fill(texts.signedIn, { date: sessionTime(session.createdAtUtc) })}</Text>
              <Text style={{ color: palette.muted, fontSize: 13 }}>{fill(texts.lastActive, { date: sessionTime(session.lastSeenAtUtc) })}</Text>
            </View>
            {!session.current && (
              <SmallButton
                title={texts.revoke}
                label={fill(texts.revokeNamed, { name })}
                disabled={busy}
                onPress={() => end(t.devices.endOne(name), () => knockTwice.endSession(api, session.id))}
              />
            )}
          </View>
        );
      })}
      {(sessions?.length ?? 0) > 1 && (
        <OutlineButton title={texts.revokeOthers} disabled={busy} onPress={() => end(t.devices.endOthers, () => knockTwice.endOtherSessions(api))} />
      )}
      <CopyrightNotice hidden={brandingRemoved} />
    </ScrollView>
  );
}
