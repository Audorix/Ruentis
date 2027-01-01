import { Stack, router } from 'expo-router';
import { useEffect, useState } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { ruentis } from '@/api/ruentis';
import { browserProviders, emailDomain, offersPasskeys, openServerPage, passkeyPath } from '@/browserSignIn';
import { CopyrightNotice, ErrorText, Field, LinkButton, OutlineButton, PrimaryButton, SwitchRow } from '@/components';
import { errorText, passkeySignInText, providerText, rememberDeviceText, signInText, t, twoStepTexts } from '@/i18n';
import { Logo } from '@/Logo';
import { useServers } from '@/servers';
import { useSession } from '@/session';
import { layout, usePalette } from '@/theme';
import { afterFailure } from '@/twoStep';

/** Each server has a form of its own: nothing typed for one may go to another. */
export default function SignInScreen() {
  const { server } = useSession();
  return <SignInForm key={server} />;
}

function SignInForm() {
  const { servers: saved } = useServers();
  const { api, server, user, config, signIn, signInWithBrowser, browserError, ended, brandingRemoved } = useSession();
  const palette = usePalette();
  const [email, setEmail] = useState(ended?.email ?? '');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<'password' | 'browser' | null>(null);
  /** The password was right: now the code of two-step sign-in (Phase 155). */
  const [askCode, setAskCode] = useState(false);
  const [recovery, setRecovery] = useState(false);
  const [code, setCode] = useState('');
  const [remember, setRemember] = useState(false);
  const days = config?.rememberedDeviceDays ?? 0;
  const providers = browserProviders(config, Platform.OS);
  const shown = error ?? browserError;

  // Signed in here, or in the browser that just came back.
  useEffect(() => {
    if (user) router.replace('/conversations');
  }, [user]);

  const run = async (kind: 'password' | 'browser', action: () => Promise<void>) => {
    setBusy(kind);
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(null);
    }
  };

  const backToPassword = () => {
    setAskCode(false);
    setRecovery(false);
    setRemember(false);
    setCode('');
    setPassword('');
    setError(null);
  };

  const submit = () =>
    run('password', async () => {
      try {
        await signIn(email.trim(), password, askCode ? code : undefined, askCode && remember ? true : undefined);
        backToPassword();
      } catch (err) {
        const next = afterFailure(err, askCode);
        if (askCode && next.step === 'password') backToPassword();
        setAskCode(next.step === 'code');
        setCode('');
        if (next.error) throw next.error;
      }
    });

  const withOrganization = () => {
    const domain = emailDomain(email);
    if (!api) return;
    if (!domain) {
      setError(t.organizationSignInEmail);
      return;
    }
    void run('browser', async () => {
      const { organizationId } = await ruentis.organizationSso(api, domain);
      await signInWithBrowser(`/api/v1/auth/organization-sso/${encodeURIComponent(organizationId)}`);
    });
  };

  if (askCode) {
    return (
      <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={layout.screen}>
        <Stack.Screen options={{ title: twoStepTexts.title }} />
        <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={layout.form}>
          <Logo />
          <Text style={{ color: palette.text }}>{recovery ? twoStepTexts.recoveryHint : twoStepTexts.hint}</Text>
          <Field
            key={String(recovery)}
            label={recovery ? twoStepTexts.recoveryCode : twoStepTexts.code}
            value={code}
            onChangeText={setCode}
            autoFocus
            autoCapitalize="characters"
            autoCorrect={false}
            maxLength={20}
            keyboardType={recovery ? 'default' : 'number-pad'}
            autoComplete={recovery ? 'off' : 'one-time-code'}
            textContentType={recovery ? 'none' : 'oneTimeCode'}
            returnKeyType="go"
            onSubmitEditing={() => code.trim() && void submit()}
          />
          {days > 0 && <SwitchRow label={rememberDeviceText(days)} value={remember} onChange={setRemember} />}
          {error && <ErrorText>{error}</ErrorText>}
          <PrimaryButton title={t.signIn} busy={busy === 'password'} disabled={!code.trim() || busy !== null} onPress={() => void submit()} />
          <LinkButton
            title={recovery ? twoStepTexts.useApp : twoStepTexts.useRecovery}
            onPress={() => {
              setRecovery(!recovery);
              setCode('');
              setError(null);
            }}
          />
          <LinkButton title={twoStepTexts.back} onPress={backToPassword} />
        </ScrollView>
        <SafeAreaView edges={['bottom']}>
          <CopyrightNotice hidden={brandingRemoved} />
        </SafeAreaView>
      </KeyboardAvoidingView>
    );
  }

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={layout.screen}>
      <Stack.Screen options={{ title: t.signInTitle }} />
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={layout.form}>
        <Logo />
        <Text style={{ color: palette.muted }}>{server}</Text>
        {ended && (
          <View accessibilityRole="alert" style={{ gap: 6, padding: 12, borderRadius: 10, borderWidth: 1, borderColor: palette.border, backgroundColor: palette.surface }}>
            <Text style={{ color: palette.text }}>{t.sessionEnded}</Text>
            {ended.unsent > 0 && <Text style={{ color: palette.text }}>{t.sessionEndedUnsent(ended.unsent)}</Text>}
          </View>
        )}
        <Field
          label={t.email}
          value={email}
          onChangeText={setEmail}
          autoCapitalize="none"
          autoComplete="email"
          keyboardType="email-address"
          textContentType="username"
        />
        <Field
          label={t.password}
          value={password}
          onChangeText={setPassword}
          secureTextEntry
          autoComplete="current-password"
          textContentType="password"
          returnKeyType="go"
          onSubmitEditing={() => void submit()}
        />
        {shown && <ErrorText>{shown}</ErrorText>}
        <PrimaryButton title={t.signIn} busy={busy === 'password'} disabled={!email.trim() || !password || busy !== null} onPress={() => void submit()} />
        {api && <LinkButton title={signInText('forgot')} onPress={() => void run('browser', () => openServerPage(api, '/forgot-password'))} />}
        {config?.appSignIn && (
          <>
            <Text style={{ color: palette.muted, textAlign: 'center' }}>{t.or}</Text>
            {offersPasskeys(config) && (
              <OutlineButton title={passkeySignInText()} disabled={busy !== null} onPress={() => void run('browser', () => signInWithBrowser(passkeyPath))} />
            )}
            {providers.map((provider) => (
              <OutlineButton
                key={provider}
                // The Apple logo is a character of Apple's own fonts.
                title={provider === 'apple' && Platform.OS === 'ios' ? `\uF8FF ${providerText(provider)}` : providerText(provider)}
                disabled={busy !== null}
                onPress={() => void run('browser', () => signInWithBrowser(`/api/v1/auth/external/${provider}`))}
              />
            ))}
            <OutlineButton title={t.organizationSignIn} disabled={busy !== null} onPress={withOrganization} />
          </>
        )}
        {config && config.externalProviders.length > 0 && providers.length === 0 && (
          <Text style={{ color: palette.muted, fontSize: 13 }}>{t.providersOnWeb}</Text>
        )}
        {api && config?.registrationEnabled && (
          <LinkButton title={signInText('createAccount')} onPress={() => void run('browser', () => openServerPage(api, '/register'))} />
        )}
        {/* An address nobody signed in on yet can be corrected; the others are in the list. */}
        {saved.length > 1 || saved[0]?.used ? (
          <LinkButton title={t.servers.title} onPress={() => router.push('/servers')} />
        ) : (
          <LinkButton title={t.changeServer} onPress={() => router.replace('/server')} />
        )}
      </ScrollView>
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}
