import { Stack, router, useLocalSearchParams } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { checkServer } from '@/api/ruentis';
import { CopyrightNotice, ErrorText, LinkButton, PrimaryButton } from '@/components';
import { t } from '@/i18n';
import { linkTarget, setOpening } from '@/linkTarget';
import { shownServer, usableServer } from '@/serverLink';
import { cannotAdd } from '@/serverRules';
import { isSignedIn, useServers } from '@/servers';
import { useSession } from '@/session';
import { showServer } from '@/showServer';
import { layout, usePalette } from '@/theme';

/** Back to where the person was, or to the app's first screen when the link started the app. */
function leave() {
  if (router.canGoBack()) router.back();
  else router.replace('/');
}

/**
 * Phase 127: a link or QR code offers a server. Anyone can make such a link, so the address stands here
 * in full and nothing is sent to it before the person agrees.
 */
export default function ConnectScreen() {
  const params = useLocalSearchParams<{ server?: string; to?: string }>();
  const offered = usableServer(typeof params.server === 'string' ? params.server : '');
  const to = typeof params.to === 'string' ? params.to : '';
  // Another link while this page is open starts it anew.
  return <Offer key={`${offered} ${to}`} offered={offered} to={to} />;
}

function Offer({ offered, to }: { offered: string | null; to: string }) {
  const target = linkTarget(to);
  const { ready, server, brandingRemoved } = useSession();
  const { servers: saved } = useServers();
  const palette = usePalette();
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // The app uses this server already: nothing to ask.
  const known = ready && !busy && !!offered && saved.some((s) => s.address === offered);
  useEffect(() => {
    if (!known || !offered) return;
    if (offered === server) leave();
    else showServer(offered);
    if (target) setOpening({ server: offered, target });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [known]);
  const shown = useRef(true);
  useEffect(() => {
    shown.current = true;
    return () => {
      shown.current = false;
    };
  }, []);

  const connect = async () => {
    if (!offered) return;
    const problem = cannotAdd(offered);
    if (problem) {
      setError(problem);
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await checkServer(offered);
      // Left meanwhile, or another link came: that answer no longer counts.
      if (!shown.current) return;
    } catch {
      setError(t.serverNotFound);
      setBusy(false);
      return;
    }
    showServer(offered);
    if (target) setOpening({ server: offered, target });
  };

  const text = { color: palette.text, fontSize: 16, lineHeight: 23 };
  return (
    <View style={layout.screen}>
      <Stack.Screen options={{ title: t.appName }} />
      {ready && !known && (
        <ScrollView contentContainerStyle={layout.form}>
          <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>
            {offered ? t.connect.title : t.serverTitle}
          </Text>
          {offered ? (
            <>
              <Text selectable style={{ color: palette.text, fontSize: 20, fontWeight: '700', padding: 14, borderRadius: 10, backgroundColor: palette.surface }}>
                {shownServer(offered)}
              </Text>
              <Text style={text}>{t.connect.text}</Text>
              {offered.startsWith('http://') && <Text style={text}>{t.connect.unprotected}</Text>}
              {server && saved.some(isSignedIn) && <Text style={text}>{t.connect.others}</Text>}
              {target && <Text style={text}>{target.pathname === '/invitations' ? t.connect.thenInvitations : t.connect.thenChat}</Text>}
              {error && <ErrorText>{error}</ErrorText>}
              <PrimaryButton title={t.connect.connect} busy={busy} onPress={() => void connect()} />
            </>
          ) : (
            <Text style={text}>{t.connect.invalid}</Text>
          )}
          {!busy && <LinkButton title={t.connect.notNow} onPress={leave} />}
        </ScrollView>
      )}
      <View style={{ flex: 1 }} />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
