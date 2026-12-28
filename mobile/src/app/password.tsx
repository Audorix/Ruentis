import { Redirect, Stack } from 'expo-router';
import { useState } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, Text } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, Field, NoticeText, PrimaryButton } from '@/components';
import { accountTexts, currentPasswordLabel, errorText, externalOnlyText, fieldError, newPasswordLabel, passwordHint, profileTexts } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Changes the password and signs out everywhere else (Phase 143). */
export default function PasswordScreen() {
  const { api, user, config, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);
  if (!user || !api) return <Redirect href="/" />;

  const submit = async () => {
    setBusy(true);
    setFailure(null);
    setSaved(false);
    try {
      await knockTwice.changePassword(api, current, next);
      setSaved(true);
      setCurrent('');
      setNext('');
    } catch (error) {
      setFailure(error);
    } finally {
      setBusy(false);
    }
  };

  const currentError = fieldError(failure, 'currentPassword');
  const nextError = fieldError(failure, 'newPassword');
  const text = { color: palette.muted, fontSize: 14, lineHeight: 20 };
  const field = { secureTextEntry: true, autoCapitalize: 'none' as const, autoCorrect: false };
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: accountTexts.password.title }} />
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 12, paddingBottom: insets.bottom + 16 }}>
        {user.hasPassword ? (
          <>
            <Text style={text}>{profileTexts.passwordHint}</Text>
            <Field label={currentPasswordLabel} value={current} onChangeText={setCurrent} autoComplete="current-password" textContentType="password" {...field} />
            {currentError && <ErrorText>{currentError}</ErrorText>}
            <Field label={newPasswordLabel} value={next} onChangeText={setNext} autoComplete="new-password" textContentType="newPassword" {...field} />
            {nextError && <ErrorText>{nextError}</ErrorText>}
            {config && <Text style={text}>{passwordHint(config.passwordMinimumLength)}</Text>}
            <PrimaryButton title={accountTexts.password.submit} busy={busy} disabled={!current || !next} onPress={() => void submit()} />
            <NoticeText>{saved ? accountTexts.password.changed : null}</NoticeText>
            {failure !== null && !currentError && !nextError && <ErrorText>{errorText(failure)}</ErrorText>}
          </>
        ) : (
          <Text style={text}>{externalOnlyText(user.externalProviders)}</Text>
        )}
        <CopyrightNotice hidden={brandingRemoved} />
      </ScrollView>
    </KeyboardAvoidingView>
  );
}
