import { reloadAppAsync } from 'expo';
import { Component, useCallback, useEffect, useState, useSyncExternalStore, type ReactNode } from 'react';
import { Modal, Pressable, ScrollView, Text, View } from 'react-native';
import { SafeAreaProvider, SafeAreaView } from 'react-native-safe-area-context';
import { knockTwice } from './api/knockTwice';
import { ErrorText, LinkButton, OutlineButton, PrimaryButton, SwitchRow } from './components';
import { crashLog } from './crashHandler';
import type { CrashReport } from './crashLog';
import { errorText, t } from './i18n';
import { useLock } from './LockGate';
import { useSession } from './session';
import { layout, usePalette } from './theme';

export const useCrashChoice = () => useSyncExternalStore(crashLog.subscribe, crashLog.choice);

/** Phase 146: a page that could not be drawn leaves an explanation and a way back in, not an empty screen. */
export class CrashPage extends Component<{ children: ReactNode }, { crashed: boolean }> {
  override state = { crashed: false };

  static getDerivedStateFromError() {
    return { crashed: true };
  }

  override componentDidCatch(error: unknown) {
    crashLog.record(error);
  }

  override render() {
    return this.state.crashed ? <SorryPage /> : this.props.children;
  }
}

function SorryPage() {
  const palette = usePalette();
  return (
    <SafeAreaProvider>
      <SafeAreaView style={{ flex: 1, backgroundColor: palette.bg }}>
        <ScrollView contentContainerStyle={[layout.form, layout.page, { flexGrow: 1, justifyContent: 'center' }]}>
          <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>
            {t.crash.pageTitle}
          </Text>
          <Text style={{ color: palette.text, fontSize: 16, lineHeight: 23 }}>{t.crash.page}</Text>
          <PrimaryButton title={t.crash.reopen} onPress={() => void reloadAppAsync()} />
        </ScrollView>
      </SafeAreaView>
    </SafeAreaProvider>
  );
}

/** Asks about the last crash once the chats are open, or sends it when the person chose that. */
export function CrashQuestion() {
  const { api, server, user, versions } = useSession();
  const { locked, covered } = useLock();
  const choice = useCrashChoice();
  // The crash of an earlier start. One that happens now is asked about next time.
  const [report, setReport] = useState<CrashReport | null>(null);
  const ready = !!api && !!user && versions.state !== 'appTooOld' && versions.state !== 'serverTooOld';
  useEffect(() => setReport(ready ? crashLog.waiting(server) : null), [ready, server]);

  useEffect(() => {
    // Without a connection it waits for the next start.
    if (report && api && choice === 'always' && crashLog.waiting(server)) knockTwice.reportCrash(api, report).then(() => crashLog.forget(), () => undefined);
  }, [report, api, choice, server]);

  const close = useCallback(() => setReport(null), []);
  if (!report || !api || choice !== 'ask' || locked || covered) return null;
  return <Question report={report} send={() => knockTwice.reportCrash(api, report)} onClose={close} />;
}

function Question({ report, send, onClose }: { report: CrashReport; send: () => Promise<unknown>; onClose: () => void }) {
  const palette = usePalette();
  const [remember, setRemember] = useState(false);
  const [showing, setShowing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const finish = (agreed: boolean) => {
    crashLog.forget();
    if (remember) crashLog.choose(agreed ? 'always' : 'never');
    onClose();
  };
  const agree = async () => {
    setBusy(true);
    setError(null);
    try {
      await send();
      finish(true);
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
    }
  };
  const text = { color: palette.text, fontSize: 16, lineHeight: 23 };
  return (
    // Back closes it without an answer: the question comes again at the next start.
    <Modal visible transparent animationType="fade" onRequestClose={onClose}>
      <SafeAreaView style={{ flex: 1, justifyContent: 'center', padding: 16, backgroundColor: 'rgba(0,0,0,0.45)' }}>
        <View accessibilityViewIsModal style={[layout.sheet, { flexShrink: 1, borderRadius: 16, backgroundColor: palette.bg }]}>
          <ScrollView style={{ flexShrink: 1 }} contentContainerStyle={{ padding: 20, gap: 12 }}>
            <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 20, fontWeight: '700' }}>
              {t.crash.title}
            </Text>
            <Text style={text}>{t.crash.question}</Text>
            <Text style={{ color: palette.muted }}>{t.crash.contents}</Text>
            <Pressable accessibilityRole="button" accessibilityState={{ expanded: showing }} onPress={() => setShowing(!showing)} style={{ paddingVertical: 12 }}>
              <Text style={{ color: palette.primary, fontWeight: '600' }}>{showing ? t.crash.hide : t.crash.show}</Text>
            </Pressable>
            {showing && (
              <Text selectable style={{ color: palette.text, backgroundColor: palette.surface, borderRadius: 8, padding: 12, fontSize: 13 }}>
                {reportLines(report)}
              </Text>
            )}
            <SwitchRow label={t.crash.remember} value={remember} onChange={setRemember} />
            {error && <ErrorText>{error}</ErrorText>}
            <PrimaryButton title={t.crash.send} busy={busy} onPress={() => void agree()} />
            <OutlineButton title={t.crash.dontSend} disabled={busy} onPress={() => finish(false)} />
            {error && <LinkButton title={t.crash.later} onPress={onClose} />}
          </ScrollView>
        </View>
      </SafeAreaView>
    </Modal>
  );
}

/** Everything the report holds, as it is sent. */
const reportLines = (r: CrashReport) =>
  [`${r.platform} ${r.osVersion}`, r.device, `Knock Twice ${r.appVersion} (${r.build})`, r.screen, `${r.name}: ${r.message}`, r.stack].filter(Boolean).join('\n');
