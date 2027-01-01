import Constants from 'expo-constants';
import { router } from 'expo-router';
import { useEffect, useState, type ReactNode } from 'react';
import { AppState, BackHandler, Keyboard, Linking, Platform, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { CopyrightNotice, LinkButton, OutlineButton, PrimaryButton } from './components';
import { shortDate, t } from './i18n';
import { OtherServerLinks } from './ServerLinks';
import { useSession } from './session';
import { toStart } from './showServer';
import { removeServer } from './signingOut';
import { layout, usePalette } from './theme';
import { storePage } from './versions';

const appleId: unknown = Constants.expoConfig?.extra?.appleId;
const store = storePage(Platform.OS, typeof appleId === 'string' ? appleId : null);

/**
 * Phase 135: when the app or the server is too old, a page in front of everything says which one to
 * update. The screens stay behind it, so after an update of the server the person continues where they were.
 */
export function VersionGate({ children }: { children: ReactNode }) {
  const { versions } = useSession();
  const stopped = versions.state === 'appTooOld' || versions.state === 'serverTooOld';
  return (
    <View style={{ flex: 1 }}>
      {/* Not collapsable: Android would move the screens to another parent whenever this page comes or goes, and can crash. */}
      <View collapsable={false} style={{ flex: 1 }} accessibilityElementsHidden={stopped} importantForAccessibility={stopped ? 'no-hide-descendants' : 'auto'}>
        {children}
      </View>
      {stopped && <Stopped app={versions.state === 'appTooOld'} needs={versions.needs} />}
    </View>
  );
}

function Stopped({ app, needs }: { app: boolean; needs: string }) {
  const { server, user, appVersion, brandingRemoved, reloadConfig, signOut, ended } = useSession();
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
    const foreground = AppState.addEventListener('change', (state) => state === 'active' && void reloadConfig());
    return () => {
      back.remove();
      foreground.remove();
    };
  }, [reloadConfig]);

  const host = (server ?? '').replace(/^https?:\/\//, '');
  const again = async () => {
    setBusy(true);
    await reloadConfig();
    setBusy(false);
  };
  const text = { color: palette.text, fontSize: 16, lineHeight: 23 };
  return (
    <SafeAreaView accessibilityViewIsModal style={{ position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: palette.bg }}>
      <ScrollView contentContainerStyle={[layout.form, { flexGrow: 1, justifyContent: 'center' }]}>
        <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>
          {app ? t.appTooOldTitle : t.serverTooOldTitle}
        </Text>
        <Text style={text}>{app ? t.appTooOld(host, needs, appVersion ?? '') : t.serverTooOld(host, needs)}</Text>
        {app && !store && <Text style={text}>{t.updateInStore}</Text>}
        {app && <Text style={{ color: palette.muted }}>{t.updateElsewhere}</Text>}
        {(user || ended) && <Text style={{ color: palette.muted }}>{t.unsentKept}</Text>}
        {app && store && <PrimaryButton title={t.updateApp} onPress={() => void Linking.openURL(store).catch(() => undefined)} />}
        {app && store ? (
          <OutlineButton title={t.checkAgain} disabled={busy} onPress={() => void again()} />
        ) : (
          <PrimaryButton title={t.checkAgain} busy={busy} onPress={() => void again()} />
        )}
        <OtherServerLinks />
        {user || ended ? (
          <LinkButton title={t.signOut} onPress={() => void signOut()} />
        ) : (
          <LinkButton
            title={t.changeServer}
            onPress={() => {
              if (server) removeServer(server);
              toStart();
            }}
          />
        )}
      </ScrollView>
      <CopyrightNotice hidden={brandingRemoved} />
    </SafeAreaView>
  );
}

/** An update is needed soon. The server's is told only to those who can do something about it. */
export function VersionNotice() {
  const { versions, user } = useSession();
  const palette = usePalette();
  if (versions.state !== 'appAging' && versions.state !== 'serverAging') return null;
  const app = versions.state === 'appAging';
  if (!app && !user?.permissions.includes('installation.manage')) return null;
  const from = versions.from ? shortDate(versions.from) : null;
  return (
    <View style={{ paddingVertical: 10, paddingHorizontal: 16, backgroundColor: palette.surface, borderBottomWidth: 1, borderColor: palette.border }}>
      <Text style={{ color: palette.text }}>{app ? t.appAging(versions.needs, from) : t.serverAging(versions.needs, from)}</Text>
      {app && store && (
        <View style={{ alignItems: 'flex-start' }}>
          <LinkButton title={t.updateApp} onPress={() => void Linking.openURL(store).catch(() => undefined)} />
        </View>
      )}
    </View>
  );
}
