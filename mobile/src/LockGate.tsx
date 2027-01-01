import { router } from 'expo-router';
import { useCallback, useEffect, useRef, useState, useSyncExternalStore, type ReactNode } from 'react';
import { AppState, BackHandler, Keyboard, Linking, Modal, Platform, Text, View } from 'react-native';
import { FullWindowOverlay } from 'react-native-screens';
import { SafeAreaView } from 'react-native-safe-area-context';
import { appLock } from './appLock';
import { CopyrightNotice, DangerButton, LinkButton, OutlineButton, PrimaryButton } from './components';
import { t } from './i18n';
import { askForOwner, canAskForOwner, hideInSwitcher } from './phoneOwner';
import { isSignedIn, useServers } from './servers';
import { useSession } from './session';
import { layout, usePalette } from './theme';

export const useLock = () => useSyncExternalStore(appLock.subscribe, appLock.current);

/** Runs when the chats come back in sight: what arrived under the lock counts as read only then. */
export function useOnVisible(run: () => void): void {
  const { locked, covered } = useLock();
  const latest = useRef(run);
  latest.current = run;
  const visible = !locked && !covered;
  const before = useRef(visible);
  useEffect(() => {
    if (visible && !before.current) latest.current();
    before.current = visible;
  }, [visible]);
}

/**
 * Phase 143: a page in front of everything until the phone's owner unlocks the app. The screens stay
 * behind it, with what was typed. When the app starts, there are no screens yet, so none shows for a moment.
 */
export function LockGate({ children }: { children: ReactNode }) {
  const session = useSession();
  const { ready } = session;
  // The lock guards the chats of every server, also while the open one asks to sign in (Phase 128).
  const others = useServers().servers.some(isSignedIn);
  const user = !!session.user || others;
  const { settings, locked, covered, concealed } = useLock();
  const hidden = settings.hide || concealed > 0;
  const [started, setStarted] = useState(!locked);

  useEffect(() => {
    const subscription = AppState.addEventListener('change', (state) => {
      if (state === 'background') appLock.background();
      else if (state === 'active') appLock.foreground();
    });
    return () => subscription.remove();
  }, []);

  useEffect(() => {
    void hideInSwitcher(hidden).catch(() => undefined);
  }, [hidden]);

  // Without anybody signed in there is nothing to lock: the sign-in is the lock.
  const open = !locked || (ready && !user);
  useEffect(() => {
    if (open) setStarted(true);
    if (ready && !user && (locked || covered)) appLock.skip();
  }, [open, ready, user, locked, covered]);

  if (!started && !open) return ready ? <LockPage starting /> : <Cover />;
  const page = !user ? null : locked ? <LockPage /> : covered ? <Cover /> : null;
  return (
    <>
      {children}
      {page && <InFront>{page}</InFront>}
    </>
  );
}

/** In front of open menus and pictures too, which are windows of their own. */
function InFront({ children }: { children: ReactNode }) {
  if (Platform.OS === 'ios') return <FullWindowOverlay>{children}</FullWindowOverlay>;
  return (
    <Modal visible animationType="none" statusBarTranslucent navigationBarTranslucent onRequestClose={() => BackHandler.exitApp()}>
      {children}
    </Modal>
  );
}

function Cover() {
  const palette = usePalette();
  return <View style={{ flex: 1, backgroundColor: palette.bg }} />;
}

function LockPage({ starting }: { starting?: boolean }) {
  const { signOutEverywhere, brandingRemoved } = useSession();
  const several = useServers().servers.filter(isSignedIn).length > 1;
  const palette = usePalette();
  const [busy, setBusy] = useState(false);
  const [possible, setPossible] = useState(true);
  const [leaving, setLeaving] = useState(false);

  const unlock = useCallback(async () => {
    setBusy(true);
    try {
      const can = await canAskForOwner().catch(() => true);
      setPossible(can);
      if (can) await appLock.unlock(askForOwner);
    } finally {
      setBusy(false);
    }
  }, []);

  // Asks by itself once each time the app comes to the front; after "Cancel" the button does.
  useEffect(() => {
    Keyboard.dismiss();
    if (AppState.currentState === 'active') void unlock();
    let away = AppState.currentState === 'background';
    const subscription = AppState.addEventListener('change', (state) => {
      // The phone may ask for the PIN in a screen of its own: that is not leaving.
      if (state === 'background') away = !appLock.isAsking();
      else if (state === 'active' && away) {
        away = false;
        void unlock();
      }
    });
    return () => subscription.remove();
  }, [unlock]);

  const leave = () => {
    setBusy(true);
    void signOutEverywhere().then(() => {
      // While the app starts there are no screens yet: the first one leads to the sign-in.
      if (starting) return;
      if (router.canDismiss()) router.dismissAll();
      router.replace('/sign-in');
    });
  };

  const text = { color: palette.text, fontSize: 16, lineHeight: 23, textAlign: 'center' as const };
  return (
    <SafeAreaView accessibilityViewIsModal style={{ flex: 1, backgroundColor: palette.bg }}>
      <View style={[layout.form, { flex: 1, justifyContent: 'center' }]}>
        <Text accessibilityRole="header" style={[layout.title, { color: palette.text, textAlign: 'center' }]}>
          {t.lock.title}
        </Text>
        <Text style={text}>{leaving ? (several ? t.lock.signOutEverywhere : t.lock.signOutWarning) : possible ? t.lock.page : t.lock.phoneUnlocked}</Text>
        {leaving ? (
          <>
            <DangerButton title={t.signOut} busy={busy} onPress={leave} />
            <OutlineButton title={t.cancel} disabled={busy} onPress={() => setLeaving(false)} />
          </>
        ) : (
          <>
            <PrimaryButton title={t.lock.unlock} busy={busy} onPress={() => void unlock()} />
            {!possible && <OutlineButton title={t.openPhoneSettings} onPress={() => void Linking.openSettings()} />}
            <LinkButton title={t.signOut} onPress={() => setLeaving(true)} />
          </>
        )}
      </View>
      <CopyrightNotice hidden={brandingRemoved} />
    </SafeAreaView>
  );
}
