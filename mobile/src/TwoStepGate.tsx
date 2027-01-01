import { router } from 'expo-router';
import { useEffect, useState, type ReactNode } from 'react';
import { AppState, BackHandler, Keyboard, Linking, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { CopyrightNotice, LinkButton, OutlineButton, PrimaryButton } from './components';
import { t } from './i18n';
import { OtherServerLinks } from './ServerLinks';
import { useSession } from './session';
import { layout, usePalette } from './theme';
import { heldBackText, noticeText } from './twoStep';

/** Two-step sign-in is set up on the web, where the account settings are. */
const openAccount = (server: string | null) => void Linking.openURL(`${server ?? ''}/account?tab=security`).catch(() => undefined);

/**
 * Phase 156: an organization requires two-step sign-in and this session does not have it. A page in
 * front of everything says what to do; the screens stay behind it, as with an old version.
 */
export function TwoStepGate({ children }: { children: ReactNode }) {
  const { user } = useSession();
  const held = user?.twoStepRule?.appBlocked === true;
  return (
    <View style={{ flex: 1 }}>
      {/* Not collapsable: Android would move the screens to another parent whenever this page comes or goes, and can crash. */}
      <View collapsable={false} style={{ flex: 1 }} accessibilityElementsHidden={held} importantForAccessibility={held ? 'no-hide-descendants' : 'auto'}>
        {children}
      </View>
      {held && <Held />}
    </View>
  );
}

function Held() {
  const { server, user, brandingRemoved, checkUser, signOut } = useSession();
  const palette = usePalette();
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    // Screens that cover the whole app, such as a chat's menu, would stay in front of this page.
    if (router.canDismiss()) router.dismissAll();
    Keyboard.dismiss();
    const back = BackHandler.addEventListener('hardwareBackPress', () => {
      BackHandler.exitApp();
      return true;
    });
    // Back from the browser: it may be set up now.
    const foreground = AppState.addEventListener('change', (state) => state === 'active' && void checkUser());
    return () => {
      back.remove();
      foreground.remove();
    };
  }, [checkUser]);

  const rule = user?.twoStepRule;
  if (!rule) return null;
  const again = async () => {
    setBusy(true);
    await checkUser();
    setBusy(false);
  };
  const { title, who, what } = heldBackText(rule);
  const text = { color: palette.text, fontSize: 16, lineHeight: 23 };
  return (
    <SafeAreaView accessibilityViewIsModal style={{ position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: palette.bg }}>
      <ScrollView contentContainerStyle={[layout.form, { flexGrow: 1, justifyContent: 'center' }]}>
        <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>{title}</Text>
        <Text style={text}>{who}</Text>
        <Text style={text}>{what}</Text>
        {rule.action === 'signInAgain' ? (
          <PrimaryButton title={t.signOut} onPress={() => void signOut()} />
        ) : (
          <>
            <PrimaryButton title={t.openInBrowser} onPress={() => openAccount(server)} />
            <OutlineButton title={t.checkAgain} disabled={busy} onPress={() => void again()} />
            <LinkButton title={t.signOut} onPress={() => void signOut()} />
          </>
        )}
        <OtherServerLinks />
        <Text style={{ color: palette.muted }}>{t.unsentKept}</Text>
      </ScrollView>
      <CopyrightNotice hidden={brandingRemoved} />
    </SafeAreaView>
  );
}

/** Before the day: who will require it, and from when. */
export function TwoStepNotice() {
  const { user, server } = useSession();
  const palette = usePalette();
  const text = user?.twoStepRule ? noticeText(user.twoStepRule) : null;
  if (!text) return null;
  return (
    <View style={{ paddingVertical: 10, paddingHorizontal: 16, backgroundColor: palette.surface, borderBottomWidth: 1, borderColor: palette.border }}>
      <Text style={{ color: palette.text }}>{text}</Text>
      <View style={{ alignItems: 'flex-start' }}>
        <LinkButton title={t.openInBrowser} onPress={() => openAccount(server)} />
      </View>
    </View>
  );
}
