import { router, Stack, useLocalSearchParams, useNavigation } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AccessibilityInfo, FlatList, KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse, ConversationSummaryResponse } from '@contracts';
import { ApiError, isUnreachable } from '@/api/client';
import { appLock } from '@/appLock';
import { useOnVisible } from '@/LockGate';
import { ruentis } from '@/api/ruentis';
import { Composer } from '@/chat/Composer';
import { ForwardSheet } from '@/chat/ForwardSheet';
import { MessageActions } from '@/chat/MessageActions';
import { MessageBubble } from '@/chat/MessageBubble';
import { playback } from '@/chat/player';
import { SafetySheet } from '@/chat/SafetySheet';
import { TimeSheet } from '@/chat/TimeSheet';
import { useMessageTools } from '@/chat/useMessageTools';
import { TranslateButton, TranslationNote } from '@/chat/useTranslator';
import { useTyping } from '@/chat/useTyping';
import { CopyrightNotice, ErrorText, LinkButton, NoticeText } from '@/components';
import { ConversationFace, useOnline } from '@/Face';
import { errorText, groupText, namedWithBot, onlineText, planningTexts, removedNotice, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { inMainTimeline, mergeHistory, receiveEntry, upsertEntry } from '@/timeline';

/**
 * One conversation: its history, live updates, files, reactions, threads and pins. Opened from
 * search or Activity with `messageId`, it loads older pages until that message is there, then
 * shows it highlighted. Without a connection it shows the newest messages kept on the phone (Phase 133).
 */
export default function ConversationScreen() {
  const { id, title, messageId } = useLocalSearchParams<{ id: string; title?: string; messageId?: string }>();
  const { api, realtime, copy, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [entries, setEntries] = useState<ConversationEntryResponse[]>(() => copy.chat(id) ?? []);
  /** The entries from the phone's copy, until the server's page replaces them. */
  const kept = useRef<ReadonlySet<string> | null>(new Set(entries.map((e) => e.id)));
  const shown = useRef(entries);
  shown.current = entries;
  const [cursor, setCursor] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [unreachable, setUnreachable] = useState(false);
  const [error, setError] = useState<string | null>(null);
  /** You were removed, or left on another device. */
  const [removed, setRemoved] = useState(false);
  const lastRead = useRef(0);
  const list = useRef<FlatList<ConversationEntryResponse>>(null);
  const jump = useRef<{ message: string; tries: number } | null>(messageId ? { message: messageId, tries: 0 } : null);
  const [jumps, setJumps] = useState(0);
  /** Phase 132: from a quote to the message it answers. */
  const openQuoted = useCallback((quotedId: string) => {
    setError(null);
    jump.current = { message: quotedId, tries: 0 };
    setJumps((n) => n + 1);
  }, []);
  const tools = useMessageTools(id, entries, setEntries, setError, { openQuoted });
  const typing = useTyping(id, tools.detail);
  const [highlight, setHighlight] = useState<string | null>(null);
  const navigation = useNavigation();
  /** Phase 146: screen readers say what arrives in the open chat. */
  const read = useRef<(entry: ConversationEntryResponse) => void>(() => undefined);
  read.current = (entry) => {
    if (entry.kind !== 'message' || !entry.actor || entry.actor.id === tools.userId || !inMainTimeline(entry) || tools.bubble.isHidden?.(entry.actor)) return;
    if (navigation.isFocused() && appLock.visible()) AccessibilityInfo.announceForAccessibility(`${entry.actor.displayName}: ${entry.body || t.fileOnly}`);
  };

  const markRead = useCallback(
    (list: readonly ConversationEntryResponse[]) => {
      const last = list.at(-1)?.sequence ?? 0;
      if (!api || !appLock.visible() || last <= lastRead.current) return;
      lastRead.current = last;
      void ruentis.markRead(api, id, last).catch(() => undefined);
    },
    [api, id],
  );
  useOnVisible(() => !kept.current && markRead(shown.current));

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const page = await ruentis.history(api, id);
      const before = kept.current;
      kept.current = null;
      if (mergeHistory(shown.current, page, before).restart) setCursor(page.hasMore ? page.nextCursor : null);
      setEntries((current) => {
        const merged = mergeHistory(current, page, before).entries;
        markRead(merged);
        return merged;
      });
      setLoaded(true);
      setRemoved(false);
      setUnreachable(false);
      setError(null);
    } catch (err) {
      if (isUnreachable(err)) {
        setUnreachable(true); // the banner says so
        return;
      }
      if (err instanceof ApiError && (err.status === 403 || err.status === 404)) {
        // No longer a member: what was kept goes too.
        copy.removeChat(id);
        setEntries([]);
        setRemoved(true);
        setError(removedNotice);
        return;
      }
      setError(errorText(err));
    }
  }, [api, copy, id, markRead]);

  // Keeps the newest messages on the phone: shortly after a change, and on leaving.
  const saved = useRef<ConversationEntryResponse[] | null>(null);
  const save = useCallback(() => {
    if (kept.current || saved.current === shown.current || shown.current.length === 0) return;
    saved.current = shown.current;
    copy.saveChat(id, shown.current);
  }, [copy, id]);
  useEffect(() => {
    if (!loaded) return;
    const timer = setTimeout(save, 1000);
    return () => clearTimeout(timer);
  }, [entries, loaded, save]);
  useEffect(() => save, [save]);
  // Phase 139: leaving the chat ends what plays there; its threads and pictures lie above it.
  useEffect(() => () => playback.stop(), []);

  useEffect(() => {
    void load();
    // Only on open; later changes arrive through realtime.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, id]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.join(id);
    const offMessage = realtime.onMessage((type, event) => {
      if (event.conversationId !== id) return;
      if (type === 'MessageCreated') read.current(event.entry);
      setEntries((current) => {
        const next = receiveEntry(current, event.entry);
        markRead(next);
        return next;
      });
    });
    // Phase 136: removed by somebody, or left on another device.
    const offRemoved = realtime.onConversationUpdated((event) => {
      if (event.conversationId === id && event.change === 'removed') void load();
    });
    const offReconnect = realtime.onReconnected(() => void load());
    return () => {
      offMessage();
      offRemoved();
      offReconnect();
      void realtime.leave(id);
    };
  }, [realtime, id, load, markRead]);

  const older = async () => {
    if (!api || !cursor) return;
    try {
      const page = await ruentis.history(api, id, cursor);
      setEntries((current) => page.items.reduce(upsertEntry, current));
      setCursor(page.hasMore ? page.nextCursor : null);
    } catch (err) {
      setError(errorText(err));
    }
  };

  // Newest first for the inverted list.
  const rows = useMemo(() => entries.filter(inMainTimeline).reverse(), [entries]);

  // Loads older pages until the target message is there (at most 30 pages), then scrolls to it.
  useEffect(() => {
    const target = jump.current;
    if (!target || (!loaded && !unreachable)) return;
    const index = rows.findIndex((e) => e.id === target.message);
    if (index >= 0) {
      jump.current = null;
      setHighlight(target.message);
      requestAnimationFrame(() => list.current?.scrollToIndex({ index, viewPosition: 0.5, animated: true }));
      return;
    }
    if (!loaded) {
      if (jumps === 0) return; // opened at a message: goes there once the connection is back
      jump.current = null;
      setError(t.notKeptMessage);
      return;
    }
    if (cursor && target.tries < 30) {
      target.tries++;
      void older();
    } else if (!cursor) {
      jump.current = null;
      setError(t.messageGone);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rows, loaded, unreachable, cursor, jumps]);
  // On its own, so a message arriving meanwhile does not keep the highlight.
  useEffect(() => {
    if (!highlight) return;
    const timer = setTimeout(() => setHighlight(null), 4000);
    return () => clearTimeout(timer);
  }, [highlight]);
  const onSaved = useCallback((entry: ConversationEntryResponse) => setEntries((current) => receiveEntry(current, entry)), []);
  const knownClientIds = useMemo(() => new Set(entries.map((e) => e.clientMessageId).filter((c): c is string => !!c)), [entries]);

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: tools.conversation?.title ?? title ?? t.chats,
          ...(tools.conversation ? { headerTitle: () => <ChatTitle conversation={tools.conversation!} /> } : {}),
          headerRight: () => !removed && (
            <View style={{ flexDirection: 'row', gap: 12 }}>
              {tools.conversation && <TranslateButton {...tools.translation} />}
              <LinkButton title={t.pins} onPress={() => router.push({ pathname: '/conversations/[id]/pins', params: { id } })} />
              <LinkButton title={groupText('details')} onPress={() => router.push({ pathname: '/conversations/[id]/details', params: { id } })} />
            </View>
          ),
        }}
      />
      <ConnectionBanner />
      {error && (
        <View style={{ paddingHorizontal: 12, paddingTop: 8 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      {tools.conversation?.partnerRoom && (
        <Text style={{ color: palette.muted, fontSize: 12, paddingHorizontal: 12, paddingTop: 6 }}>{t.partnerRoomNotice}</Text>
      )}
      <TranslationNote {...tools.translation} />
      <FlatList
        ref={list}
        inverted
        onViewableItemsChanged={tools.translation.onViewableItemsChanged}
        onScrollToIndexFailed={(info) => {
          // Rows have different heights: get close first, then try again once they are measured.
          list.current?.scrollToOffset({ offset: info.averageItemLength * info.index, animated: false });
          setTimeout(() => list.current?.scrollToIndex({ index: info.index, viewPosition: 0.5, animated: true }), 100);
        }}
        data={rows}
        keyExtractor={(e) => e.id}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListFooterComponent={cursor ? <LinkButton title={t.olderMessages} onPress={() => void older()} /> : undefined}
        ListEmptyComponent={!loaded && !error ? <Text style={{ color: palette.muted }}>{unreachable ? t.notKept : t.loading}</Text> : undefined}
        renderItem={({ item }) => (
          <MessageBubble entry={item} mine={item.actor?.id === tools.userId} userId={tools.userId} actions={tools.bubble} highlighted={item.id === highlight} />
        )}
      />
      {typing && (
        <Text accessibilityLiveRegion="polite" numberOfLines={1} style={{ color: palette.muted, fontSize: 13, fontStyle: 'italic', paddingHorizontal: 14, paddingBottom: 4 }}>
          {typing}
        </Text>
      )}
      <NoticeText>{tools.notice}</NoticeText>
      {!removed && (
        <Composer
          conversationId={id}
          entries={entries}
          conversationType={tools.conversation?.type}
          candidates={tools.candidates}
          composing={tools.composing}
          onComposingEnd={tools.endComposing}
          knownClientIds={knownClientIds}
          onSaved={onSaved}
          onError={setError}
          onNotice={tools.notify}
        />
      )}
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

/** Phase 140: whose chat this is, and whether they are online. */
function ChatTitle({ conversation }: { conversation: ConversationSummaryResponse }) {
  const palette = usePalette();
  const online = useOnline();
  const here = !!conversation.counterpart && online.has(conversation.counterpart.id);
  const title = namedWithBot(conversation.title, conversation.counterpart);
  return (
    <View accessible accessibilityRole="header" accessibilityLabel={here ? `${title}, ${onlineText}` : title} style={{ flexDirection: 'row', alignItems: 'center', gap: 8, flexShrink: 1 }}>
      <ConversationFace conversation={conversation} size={34} online={here} />
      <View style={{ flexShrink: 1 }}>
        <Text numberOfLines={1} style={{ color: palette.text, fontSize: 17, fontWeight: '600' }}>
          {title}
        </Text>
        {here && <Text style={{ color: palette.muted, fontSize: 12 }}>{onlineText}</Text>}
      </View>
    </View>
  );
}
