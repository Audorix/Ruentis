import { Redirect, router, Stack, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Pressable, Text } from 'react-native';
import type { PrivateChatResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { PrivatePage, privateHeader, PrivatePerson, styles } from '@/chat/PrivateParts';
import { ErrorText } from '@/components';
import { errorText, fill, privateTexts as texts, sessionTime, t } from '@/i18n';
import { useSession } from '@/session';
import { privatePalette as colors } from '@/theme';

/** The private chats running now, and invitations to them (Phase 144). */
export default function PrivateChatsScreen() {
  const { api, realtime, user } = useSession();
  const [chats, setChats] = useState<PrivateChatResponse[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const load = useCallback(async () => {
    if (!api) return;
    try {
      setChats(await knockTwice.privateChats(api));
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);
  useFocusEffect(useCallback(() => void load(), [load]));
  useEffect(() => {
    if (!realtime) return;
    const offs = [realtime.onPrivateChat(() => void load()), realtime.onReconnected(() => void load())];
    return () => offs.forEach((off) => off());
  }, [realtime, load]);
  if (!user) return <Redirect href="/" />;

  return (
    <PrivatePage>
      <Stack.Screen options={{ title: texts.listTitle, ...privateHeader }} />
      <Text style={styles.muted}>{texts.listSubtitle}</Text>
      {error && <ErrorText>{error}</ErrorText>}
      {!chats && !error && <ActivityIndicator color={colors.primary} />}
      {chats?.length === 0 && (
        <>
          <Text accessibilityRole="header" style={styles.title}>
            {texts.noneTitle}
          </Text>
          <Text style={styles.text}>{t.privateChat.howToStart}</Text>
        </>
      )}
      {chats?.map((chat) => (
        <Pressable
          key={chat.id}
          accessibilityRole="button"
          onPress={() => router.push({ pathname: '/private/[id]', params: { id: chat.id } })}
          style={({ pressed }) => [styles.card, { opacity: pressed ? 0.7 : 1 }]}
        >
          {chat.counterpart && (
            <PrivatePerson
              user={chat.counterpart}
              status={
                chat.status === 'active'
                  ? fill(texts.activeSince, { time: sessionTime(chat.acceptedAtUtc ?? chat.createdAtUtc) })
                  : chat.isInitiator
                    ? texts.waitingShort
                    : texts.invitedShort
              }
            />
          )}
        </Pressable>
      ))}
    </PrivatePage>
  );
}
