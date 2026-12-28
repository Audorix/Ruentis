import { Stack, router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect } from 'react';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { t } from '@/i18n';
import { IncomingShares } from '@/IncomingShares';
import { LiveNotifications } from '@/LiveNotifications';
import { setUpNotifications } from '@/push';
import { SessionProvider, useSession } from '@/session';
import { usePalette } from '@/theme';
import { VersionGate } from '@/VersionGate';

setUpNotifications(t.notificationsChannel);

/** Phase 133: the session ended: closes the open screens; the list below them leads to sign-in. */
function LeaveWhenEnded() {
  const { ended } = useSession();
  useEffect(() => {
    if (ended && router.canDismiss()) router.dismissAll();
  }, [ended]);
  return null;
}

export default function RootLayout() {
  const palette = usePalette();
  return (
    <SafeAreaProvider>
      <SessionProvider>
        <StatusBar style="auto" />
        <LiveNotifications />
        <IncomingShares />
        <LeaveWhenEnded />
        <VersionGate>
          <Stack
            screenOptions={{
              headerStyle: { backgroundColor: palette.bg },
              headerTintColor: palette.text,
              contentStyle: { backgroundColor: palette.bg },
            }}
          />
        </VersionGate>
      </SessionProvider>
    </SafeAreaProvider>
  );
}
