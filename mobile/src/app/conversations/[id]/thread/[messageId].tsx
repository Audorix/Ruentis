import { Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FlatList, KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse } from '@contracts';
import { appLock } from '@/appLock';
import { useOnVisible } from '@/LockGate';
import { knockTwice } from '@/api/knockTwice';
import { Composer } from '@/chat/Composer';
import { ForwardSheet } from '@/chat/ForwardSheet';
import { MessageActions } from '@/chat/MessageActions';
import { MessageBubble } from '@/chat/MessageBubble';
import { SafetySheet } from '@/chat/SafetySheet';
import { TimeSheet } from '@/chat/TimeSheet';
import { useMessageTools } from '@/chat/useMessageTools';
import { TranslationNote } from '@/chat/useTranslator';
import { CopyrightNotice, ErrorText, LinkButton, NoticeText } from '@/components';
import { errorText, planningTexts, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { upsertEntry } from '@/timeline';

/** A message's thread: the message itself, its replies, following, and a composer for replies. */
export default function ThreadScreen() {
  const { id, messageId } = useLocalSearchParams<{ id: string; messageId: string }>();
  const { api, realtime, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  // The root message and its replies in one list, so reactions and pins update both the same way.
  const [entries, setEntries] = useState<ConversationEntryResponse[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [following, setFollowing] = useState<boolean | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const lastRead = useRef(0);
  const tools = useMessageTools(id, entries, setEntries, setError, { inThread: true, alwaysVisible: messageId });

  const markRead = useCallback(
    (list: readonly ConversationEntryResponse[]) => {
      const last = list.filter((e) => e.id !== messageId).at(-1)?.sequence ?? 0;
      if (!api || !appLock.visible() || last <= lastRead.current) return;
      lastRead.current = last;
      void knockTwice.markThreadRead(api, id, messageId, last).catch(() => undefined);
    },
    [api, id, messageId],
  );
  useOnVisible(() => markRead(entries));

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const thread = await knockTwice.thread(api, id, messageId);
      setEntries((current) => {
        const merged = [thread.root, ...thread.items].reduce(upsertEntry, current);
        markRead(merged);
        return merged;
      });
      setCursor((current) => (loaded ? current : thread.hasMore ? thread.nextCursor : null));
      setFollowing(thread.following);
      setLoaded(true);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api, id, messageId, loaded, markRead]);

  useEffect(() => {
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, id, messageId]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.join(id);
    const offMessage = realtime.onMessage((_type, event) => {
      if (event.conversationId !== id || (event.entry.id !== messageId && event.entry.threadRootId !== messageId)) return;
      setEntries((current) => {
        const next = upsertEntry(current, event.entry);
        markRead(next);
        return next;
      });
    });
    const offReconnect = realtime.onReconnected(() => void load());
    return () => {
      offMessage();
      offReconnect();
    };
  }, [realtime, id, messageId, load, markRead]);

  const older = async () => {
    if (!api || !cursor) return;
    try {
      const page = await knockTwice.thread(api, id, messageId, cursor);
      setEntries((current) => page.items.reduce(upsertEntry, current));
      setCursor(page.hasMore ? page.nextCursor : null);
    } catch (err) {
      setError(errorText(err));
    }
  };

  const toggleFollow = () => {
    if (!api || following === null) return;
    const next = !following;
    knockTwice.followThread(api, id, messageId, next).then(() => setFollowing(next), (err: unknown) => setError(errorText(err)));
  };

  const root = entries.find((e) => e.id === messageId);
  const replies = useMemo(() => entries.filter((e) => e.id !== messageId).reverse(), [entries, messageId]);
  const knownClientIds = useMemo(() => new Set(entries.map((e) => e.clientMessageId).filter((c): c is string => !!c)), [entries]);
  const bubble = (entry: ConversationEntryResponse) => <MessageBubble entry={entry} mine={entry.actor?.id === tools.userId} userId={tools.userId} actions={tools.bubble} />;

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: t.thread,
          headerRight: () => (following === null ? null : <LinkButton title={following ? t.unfollow : t.follow} onPress={toggleFollow} />),
        }}
      />
      <ConnectionBanner />
      {error && (
        <View style={{ paddingHorizontal: 12, paddingTop: 8 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      <TranslationNote {...tools.translation} />
      <FlatList
        inverted
        onViewableItemsChanged={tools.translation.onViewableItemsChanged}
        data={replies}
        keyExtractor={(e) => e.id}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListFooterComponent={
          <View style={{ gap: 8, paddingBottom: 8 }}>
            {root && bubble(root)}
            <View style={{ height: 1, backgroundColor: palette.border, marginVertical: 4 }} />
            {cursor && <LinkButton title={t.olderMessages} onPress={() => void older()} />}
          </View>
        }
        ListEmptyComponent={<Text style={{ color: palette.muted, textAlign: 'center' }}>{loaded ? t.noReplies : t.loading}</Text>}
        renderItem={({ item }) => bubble(item)}
      />
      <NoticeText>{tools.notice}</NoticeText>
      <Composer
        conversationId={id}
        threadRootId={messageId}
        entries={entries}
        conversationType={tools.conversation?.type}
        candidates={tools.candidates}
        composing={tools.composing}
        onComposingEnd={tools.endComposing}
        knownClientIds={knownClientIds}
        onSaved={(entry) => {
          setEntries((current) => upsertEntry(current, entry));
          // Replying follows the thread on the server; changing a message does not.
          if (!entry.editedAtUtc) setFollowing(true);
        }}
        onError={setError}
        onNotice={tools.notify}
      />
      <View style={{ paddingBottom: insets.bottom }}>
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
      <MessageActions entry={tools.selected} userId={tools.userId} pinnedFileIds={tools.pinnedFileIds} handlers={tools.handlers} onClose={tools.closeActions} />
      <TimeSheet title={planningTexts.remindMe} visible={!!tools.reminding} onPick={tools.remindAt} onClose={tools.closeReminding} />
      <SafetySheet target={tools.safety} onClose={tools.closeSafety} />
      <ForwardSheet conversationId={id} entry={tools.forwarding} onDone={tools.forwarded} onClose={tools.closeForward} />
    </KeyboardAvoidingView>
  );
}
