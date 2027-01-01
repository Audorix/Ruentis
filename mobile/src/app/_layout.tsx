import { Stack, router, useSegments } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, type ReactNode } from 'react';
import { View } from 'react-native';
import { SafeAreaProvider, useSafeAreaInsets } from 'react-native-safe-area-context';
import { CrashPage, CrashQuestion } from '@/Crashes';
import { crashLog } from '@/crashHandler';
import { clearPrivateFiles } from '@/files';
import { t } from '@/i18n';
import { IncomingShares } from '@/IncomingShares';
import { LockGate } from '@/LockGate';
import { LiveNotifications } from '@/LiveNotifications';
import { OtherServers } from '@/OtherServers';
import { setUpNotifications } from '@/push';
import { SessionProvider, useSession } from '@/session';
import { layout, usePalette } from '@/theme';
import { TwoStepGate } from '@/TwoStepGate';
import { VersionGate } from '@/VersionGate';
import { ChatsBeside, useChatsBeside } from '@/wide';

setUpNotifications(t.notificationsChannel);
// Phase 144: the phone closed the app while a private chat was open.
clearPrivateFiles();

/** Phase 133: the session ended: closes the open screens; the list below them leads to sign-in. */
function LeaveWhenEnded() {
  const { ended } = useSession();
  useEffect(() => {
    if (ended && router.canDismiss()) router.dismissAll();
  }, [ended]);
  return null;
}

/** Pages that use the whole width; the others keep a readable one on a tablet (Phase 146). */
const fullWidth = ['index', 'media', 'conversations/index', 'conversations/[id]/index', 'conversations/[id]/thread/[messageId]', 'support/[id]/index', 'private/[id]'];

function Pages() {
  const palette = usePalette();
  const beside = useChatsBeside();
  const insets = useSafeAreaInsets();
  // Clear of the camera when the phone lies on its side. The title bar does this itself, and pictures use the whole screen.
  const edges = { paddingLeft: beside ? 0 : insets.left, paddingRight: insets.right };
  return (
    <Stack
      screenOptions={({ route, navigation }) => ({
        headerStyle: { backgroundColor: palette.bg },
        headerTintColor: palette.text,
        contentStyle: [{ backgroundColor: palette.bg }, route.name !== 'media' && edges, !fullWidth.includes(route.name) && layout.page],
        // Back from a page chosen in the list beside it would lead to an empty page.
        headerBackVisible: !beside || navigation.getState().routes.findIndex((r: { key: string }) => r.key === route.key) > 1,
        animation: beside ? 'none' : 'default',
      })}
    />
  );
}

/** The chats beside the page when there is room. */
function Sides({ children }: { children: ReactNode }) {
  const palette = usePalette();
  const beside = useChatsBeside();
  const segments: readonly string[] = useSegments();
  // Before the page below is drawn: a crash in it belongs to it, not to the page before.
  const { server } = useSession();
  crashLog.at(segments, server);
  return (
    <View style={{ flex: 1, flexDirection: 'row', backgroundColor: palette.bg }}>
      {beside && <ChatsBeside />}
      <View style={{ flex: 1 }}>{children}</View>
    </View>
  );
}

export default function RootLayout() {
  return (
    <CrashPage>
    <SafeAreaProvider>
      <SessionProvider>
        <StatusBar style="auto" />
        <LiveNotifications />
        <OtherServers />
        <IncomingShares />
        <LeaveWhenEnded />
        <VersionGate>
          <LockGate>
            <TwoStepGate>
              <Sides>
                <Pages />
              </Sides>
            </TwoStepGate>
            <CrashQuestion />
          </LockGate>
        </VersionGate>
      </SessionProvider>
    </SafeAreaProvider>
    </CrashPage>
  );
}
