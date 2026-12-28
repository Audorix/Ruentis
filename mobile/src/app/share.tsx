import { Redirect, router, Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import { ActivityIndicator, FlatList, Image, KeyboardAvoidingView, Platform, Pressable, Text, TextInput, View } from 'react-native';
import { SafeAreaView, useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationSummaryResponse } from '@contracts';
import { knockTwice, type LocalFile } from '@/api/knockTwice';
import { forwardTargets } from '@/chat/rules';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { ConversationFace } from '@/Face';
import { formatSize } from '@/files';
import { errorText, t, toolText } from '@/i18n';
import { shareInbox } from '@/incomingShare';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Phase 142: another app shared something; the person picks the chat whose message field takes it. */
export default function ShareScreen() {
  const { from } = useLocalSearchParams<{ from?: string }>();
  const { api, copy, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const share = useSyncExternalStore(shareInbox.subscribe, shareInbox.current);
  const [conversations, setConversations] = useState<readonly ConversationSummaryResponse[] | null>(() => copy.list());
  const [filter, setFilter] = useState('');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!api) return;
    knockTwice.conversations(api).then(setConversations, (err: unknown) => {
      // The chats kept on the phone do as well: text waits there until the connection is back.
      if (!copy.list()) setError(errorText(err));
    });
  }, [api, copy]);

  const latest = useRef(share);
  latest.current = share;
  // Leaving without a choice, also with the back button. A share handed over is no longer the current one.
  useEffect(
    () => () => {
      const left = shareInbox.current();
      if (left && left.id === latest.current?.id) shareInbox.discard(left.id);
    },
    [],
  );

  const shown = useMemo(() => forwardTargets(conversations ?? [], filter), [conversations, filter]);
  const usable = share?.status === 'ready' && (!!share.text || share.files.length > 0);

  const close = useCallback(() => {
    if (router.canGoBack()) router.back();
    else router.replace('/conversations');
  }, []);
  const pick = (conversation: ConversationSummaryResponse) => {
    if (!usable) return;
    // The open chat has a message field already; a second one on top would work against its draft.
    const open = from === `/conversations/${conversation.id}`;
    shareInbox.handOver(conversation.id, open);
    if (open) {
      router.back();
      return;
    }
    if (router.canDismiss()) router.dismissAll();
    router.push({ pathname: '/conversations/[id]', params: { id: conversation.id, title: conversation.title } });
  };

  if (!user) return <Redirect href="/" />;

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.shareTitle, headerRight: () => <LinkButton title={t.cancel} onPress={close} /> }} />
      <View style={{ padding: 12, gap: 10, borderBottomWidth: 1, borderBottomColor: palette.border }}>
        {share?.status === 'reading' && (
          <View accessibilityLiveRegion="polite" style={{ flexDirection: 'row', gap: 10, alignItems: 'center' }}>
            <ActivityIndicator color={palette.primary} />
            <Text style={{ color: palette.muted }}>{t.loading}</Text>
          </View>
        )}
        {!!share?.text && (
          <Text numberOfLines={3} style={{ color: palette.text, backgroundColor: palette.surface, borderRadius: 10, padding: 10 }}>
            {share.text}
          </Text>
        )}
        {!!share?.files.length && <SharedFiles files={share.files} />}
        {share?.status === 'ready' && share.incomplete && <ErrorText>{usable ? t.shareIncomplete : t.shareUnreadable}</ErrorText>}
        {usable && <Text style={{ color: palette.muted, fontSize: 13 }}>{t.shareHint}</Text>}
        {error && <ErrorText>{error}</ErrorText>}
        <TextInput
          accessibilityLabel={toolText('forwardFilter')}
          placeholder={toolText('forwardFilter')}
          placeholderTextColor={palette.muted}
          autoCorrect={false}
          value={filter}
          onChangeText={setFilter}
          style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
        />
      </View>
      <FlatList
        accessibilityLabel={t.shareTitle}
        style={{ flex: 1 }}
        keyboardShouldPersistTaps="handled"
        data={shown}
        keyExtractor={(c) => c.id}
        ListEmptyComponent={error ? undefined : <Text style={{ color: palette.muted, padding: 16 }}>{conversations ? t.shareNoChats : t.loading}</Text>}
        renderItem={({ item }) => (
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ disabled: !usable }}
            disabled={!usable}
            onPress={() => pick(item)}
            style={({ pressed }) => ({ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 60, paddingHorizontal: 16, paddingVertical: 8, opacity: usable ? 1 : 0.5, backgroundColor: pressed ? palette.surface : palette.bg })}
          >
            <ConversationFace conversation={item} />
            <View style={{ flex: 1, minWidth: 0 }}>
              <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16 }}>
                {item.title}
              </Text>
              {!!item.organizationName && (
                <Text numberOfLines={1} style={{ color: palette.muted, fontSize: 13 }}>
                  {item.organizationName}
                </Text>
              )}
            </View>
          </Pressable>
        )}
      />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}

function SharedFiles({ files }: { files: readonly LocalFile[] }) {
  const palette = usePalette();
  const pictures = files.filter((f) => f.type.startsWith('image/')).slice(0, 5);
  const first = files[0]!;
  return (
    <View style={{ gap: 6 }}>
      {pictures.length > 0 && (
        <View style={{ flexDirection: 'row', gap: 6 }}>
          {pictures.map((f) => (
            <Image key={f.uri} source={{ uri: f.uri }} accessibilityLabel={f.name} style={{ width: 56, height: 56, borderRadius: 8, backgroundColor: palette.surface }} />
          ))}
        </View>
      )}
      <Text numberOfLines={2} style={{ color: palette.text }}>
        {files.length === 1 ? `${first.name}${first.size ? ` · ${formatSize(first.size)}` : ''}` : t.shareFiles(files.length)}
      </Text>
    </View>
  );
}
