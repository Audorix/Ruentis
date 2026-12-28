import { Redirect, router, Stack, useLocalSearchParams } from 'expo-router';
import { useState } from 'react';
import { Text } from 'react-native';
import { knockTwice } from '@/api/knockTwice';
import { PrivatePage, privateHeader, PrivateRules, styles } from '@/chat/PrivateParts';
import { ErrorText, LinkButton, PrimaryButton } from '@/components';
import { errorText, fill, privateTexts as texts, t } from '@/i18n';
import { useSession } from '@/session';

/** Before the invitation to a private chat goes out: what it means (Phase 144). */
export default function NewPrivateChatScreen() {
  const { userId, name = '', org } = useLocalSearchParams<{ userId: string; name?: string; org?: string }>();
  const { api, user } = useSession();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  if (!user || !api) return <Redirect href="/" />;

  const invite = async () => {
    setBusy(true);
    setError(null);
    try {
      const chat = await knockTwice.startPrivateChat(api, userId, org || undefined);
      router.replace({ pathname: '/private/[id]', params: { id: chat.id } });
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
    }
  };
  return (
    <PrivatePage>
      <Stack.Screen options={{ title: texts.title, ...privateHeader }} />
      <Text accessibilityRole="header" style={styles.title}>
        {fill(texts.withTitle, { name })}
      </Text>
      <Text style={styles.text}>
        {fill(texts.mustAccept, { name })} {texts.noMessagesSent}
      </Text>
      <PrivateRules initiator={null} />
      {error && <ErrorText>{error}</ErrorText>}
      <PrimaryButton title={texts.sendInvitation} busy={busy} onPress={() => void invite()} />
      <LinkButton title={t.cancel} onPress={() => router.back()} />
    </PrivatePage>
  );
}
