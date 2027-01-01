import { Stack } from 'expo-router';
import { useState } from 'react';
import { KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { checkServer } from '@/api/ruentis';
import { normalizeServerAddress } from '@/api/serverAddress';
import { CopyrightNotice, ErrorText, Field, PrimaryButton } from '@/components';
import { t } from '@/i18n';
import { Logo } from '@/Logo';
import { cannotAdd } from '@/serverRules';
import { servers, useServers } from '@/servers';
import { useSession } from '@/session';
import { showServer } from '@/showServer';
import { layout, usePalette } from '@/theme';

/** Which Ruentis server to use (self-hosted, so there is no default): at the first start, or one more (Phase 128). */
export default function ServerScreen() {
  const { server, brandingRemoved } = useSession();
  const palette = usePalette();
  const { servers: saved } = useServers();
  const adding = saved.some((s) => s.used);
  // An address nobody signed in on yet may only need a correction.
  const [address, setAddress] = useState(() => (server && !servers.find(server)?.used ? server : ''));
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    const normalized = normalizeServerAddress(address);
    if (!normalized) {
      setError(t.serverInvalid);
      return;
    }
    const problem = cannotAdd(normalized);
    if (problem) {
      setError(problem);
      return;
    }
    setBusy(true);
    setError(null);
    try {
      if (!servers.find(normalized)) await checkServer(normalized);
      showServer(normalized);
    } catch {
      setError(t.serverNotFound);
    } finally {
      setBusy(false);
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={layout.screen}>
      <Stack.Screen options={{ title: adding ? t.servers.add : t.appName }} />
      <View style={layout.form}>
        {!adding && <Logo />}
        <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>
          {adding ? t.servers.addTitle : t.serverTitle}
        </Text>
        <Text style={{ color: palette.muted }}>{t.serverHelp}</Text>
        <Field
          label={t.serverLabel}
          value={address}
          onChangeText={setAddress}
          placeholder={t.serverPlaceholder}
          autoCapitalize="none"
          autoCorrect={false}
          keyboardType="url"
          returnKeyType="go"
          onSubmitEditing={() => void submit()}
        />
        {error && <ErrorText>{error}</ErrorText>}
        <PrimaryButton title={t.continue} busy={busy} onPress={() => void submit()} />
        <Text style={{ color: palette.muted }}>{t.serverScan}</Text>
      </View>
      <View style={{ flex: 1 }} />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}
