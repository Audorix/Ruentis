import { Redirect, Stack, router } from 'expo-router';
import { useEffect, useState } from 'react';
import { ActivityIndicator, Alert, KeyboardAvoidingView, Platform, ScrollView, Text } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { AccountDeletionCheckResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { DangerButton, ErrorText, Field, LinkButton } from '@/components';
import { deletionError, deletionText, errorText, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/**
 * Deleting the account (Phase 134), with the web app's rules: refused for the only owner of an
 * organization and the last administrator, and confirmed with the password (or, without one, the
 * email address). The stores require it in apps where an account can be created.
 */
export default function DeleteAccountScreen() {
  const { api, user, deleteAccount } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [check, setCheck] = useState<AccountDeletionCheckResponse | null>(null);
  const [secret, setSecret] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (!api) return;
    let current = true;
    setError(null);
    knockTwice.deletionCheck(api).then(
      (next) => current && setCheck(next),
      (err) => current && setError(errorText(err)),
    );
    return () => {
      current = false;
    };
  }, [api, attempt]);

  if (!user || !api) return <Redirect href="/" />;

  const submit = async () => {
    if (!check) return;
    setBusy(true);
    setError(null);
    try {
      await deleteAccount(check.requiresPassword ? { password: secret } : { confirmEmail: secret.trim() });
      router.dismissAll();
      router.replace('/sign-in');
      Alert.alert(deletionText('done'));
    } catch (err) {
      setBusy(false);
      setError(err instanceof ApiError && err.code === 'validation_failed' ? deletionError(check.requiresPassword) : errorText(err));
    }
  };

  const text = { color: palette.text, fontSize: 15, lineHeight: 21 } as const;
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1, backgroundColor: palette.bg }}>
      <Stack.Screen options={{ title: deletionText('title') }} />
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 20, gap: 12, paddingBottom: insets.bottom + 20 }}>
        <Text style={text}>{deletionText('summary')}</Text>
        {!check && !error && <ActivityIndicator color={palette.primary} />}
        {!check && error && <LinkButton title={t.tryAgain} onPress={() => setAttempt((n) => n + 1)} />}
        {check && !check.canDelete && (
          <>
            {check.lastAdministrator && <ErrorText>{deletionText('lastAdministrator')}</ErrorText>}
            {check.blockingOrganizations.length > 0 && (
              <>
                <ErrorText>{deletionText('soleOwner')}</ErrorText>
                {check.blockingOrganizations.map((organization) => (
                  <Text key={organization.organizationId} style={[text, { fontWeight: '600' }]}>{`•  ${organization.name}`}</Text>
                ))}
              </>
            )}
          </>
        )}
        {check?.canDelete && (
          <>
            {(['erased', 'kept', 'final'] as const).map((key) => (
              <Text key={key} style={text}>{`•  ${deletionText(key)}`}</Text>
            ))}
            <Field
              label={check.requiresPassword ? deletionText('password') : deletionText('typeEmail', { email: user.email })}
              value={secret}
              onChangeText={setSecret}
              autoCapitalize="none"
              autoCorrect={false}
              {...(check.requiresPassword
                ? { secureTextEntry: true, autoComplete: 'current-password' as const, textContentType: 'password' as const }
                : { keyboardType: 'email-address' as const, autoComplete: 'off' as const })}
            />
            <DangerButton title={deletionText('confirm')} busy={busy} disabled={!secret.trim()} onPress={() => void submit()} />
          </>
        )}
        {error && <ErrorText>{error}</ErrorText>}
        <LinkButton title={deletionText('cancel')} onPress={() => router.back()} />
      </ScrollView>
    </KeyboardAvoidingView>
  );
}
