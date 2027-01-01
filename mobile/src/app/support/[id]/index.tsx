import { Redirect, router, Stack, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FlatList, KeyboardAvoidingView, Platform, Pressable, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse, SupportConversationResponse, SupportNoteResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { appLock } from '@/appLock';
import { useOnVisible } from '@/LockGate';
import { ruentis } from '@/api/ruentis';
import { Composer } from '@/chat/Composer';
import { MessageActions } from '@/chat/MessageActions';
import { MessageBubble } from '@/chat/MessageBubble';
import { playback } from '@/chat/player';
import { RichText } from '@/chat/RichText';
import { SafetySheet } from '@/chat/SafetySheet';
import { TimeSheet } from '@/chat/TimeSheet';
import { useMessageTools } from '@/chat/useMessageTools';
import { TranslateButton, TranslationNote } from '@/chat/useTranslator';
import { useTyping } from '@/chat/useTyping';
import { Choices, CopyrightNotice, ErrorText, LinkButton, NoticeText, SmallButton } from '@/components';
import { errorText, fill, formatTime, namedWithBot, planningTexts, support, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { caseLines, fillSavedReply, type CaseLine } from '@/support';
import { CaseChips } from '@/support/CaseChips';
import { CaseHelp } from '@/support/CaseHelp';
import { NoteComposer } from '@/support/NoteComposer';
import { SavedReplies } from '@/support/SavedReplies';
import { useCaseChange, useCaseEvents } from '@/support/useCase';
import { usePalette } from '@/theme';
import { mergeHistory, receiveEntry, upsertEntry } from '@/timeline';

const refreshMs = 30_000;

/**
 * One support case (Phase 141): what the customer and the team wrote, the team's notes, and a field
 * that is either a reply to the customer or a note. Whoever may see the case can read it; answering
 * takes part in it first, as on the web.
 */
export default function CaseScreen() {
  const { id, org } = useLocalSearchParams<{ id: string; org?: string }>();
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [item, setItem] = useState<SupportConversationResponse | null>(null);
  const [entries, setEntries] = useState<ConversationEntryResponse[]>([]);
  const shown = useRef(entries);
  shown.current = entries;
  const [notes, setNotes] = useState<SupportNoteResponse[]>([]);
  const [team, setTeam] = useState<ReadonlySet<string>>(new Set());
  const [cursor, setCursor] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [gone, setGone] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [mode, setMode] = useState<'reply' | 'note'>('reply');
  const [replies, setReplies] = useState(false);
  const [insert, setInsert] = useState<{ text: string; below?: boolean } | null>(null);
  const [noteInsert, setNoteInsert] = useState<{ text: string } | null>(null);
  const tools = useMessageTools(id, entries, setEntries, setError);
  const typing = useTyping(id, tools.detail);
  const participating = useRef(false);
  participating.current ||= !!item?.participating;
  const focused = useRef(false);
  const lastRead = useRef(0);

  const markRead = useCallback(() => {
    const last = shown.current.at(-1)?.sequence ?? 0;
    if (!api || !appLock.visible() || !focused.current || !participating.current || last <= lastRead.current) return;
    lastRead.current = last;
    void ruentis.markRead(api, id, last).catch(() => undefined);
  }, [api, id]);
  useEffect(markRead, [entries, item?.participating, markRead]);
  useOnVisible(markRead);

  const request = useRef(0);
  const load = useCallback(async () => {
    if (!api) return;
    const mine = ++request.current;
    try {
      const [next, page, team] = await Promise.all([ruentis.supportCase(api, id), ruentis.supportHistory(api, id), ruentis.supportNotes(api, id)]);
      if (mine !== request.current) return;
      setItem(next);
      setNotes(team);
      if (mergeHistory(shown.current, page, null).restart || shown.current.length === 0) setCursor(page.hasMore ? page.nextCursor : null);
      setEntries((current) => mergeHistory(current, page, null).entries);
      setLoaded(true);
      setGone(false);
      setLoadError(null);
    } catch (err) {
      if (mine !== request.current) return;
      if (err instanceof ApiError && (err.status === 403 || err.status === 404)) {
        setGone(true);
        setEntries([]);
        setNotes([]);
      }
      setLoadError(errorText(err));
    }
  }, [api, id]);

  // Also on coming back from managing it. What visitors write is announced only to people taking part.
  useFocusEffect(
    useCallback(() => {
      focused.current = true;
      markRead();
      void load();
      const timer = setInterval(() => {
        if (!participating.current) void load();
      }, refreshMs);
      return () => {
        focused.current = false;
        clearInterval(timer);
      };
    }, [load, markRead]),
  );
  useCaseEvents(id, load);
  useEffect(() => () => playback.stop(), []);

  useEffect(() => {
    if (!api || !org) return;
    ruentis.organizationMembers(api, org).then((members) => setTeam(new Set(members.map((m) => m.user.id))), () => undefined);
  }, [api, org]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.join(id);
    const off = realtime.onMessage((_type, event) => {
      if (event.conversationId === id) setEntries((current) => receiveEntry(current, event.entry));
    });
    return () => {
      off();
      void realtime.leave(id);
    };
  }, [realtime, id]);

  const { busy, change } = useCaseChange(setItem, load, setError);
  /** Nothing to wait for when you take part already. */
  const takePart = useCallback(() => {
    if (participating.current || !api) return undefined;
    return ruentis.joinCase(api, id).then((next) => {
      participating.current = true;
      setItem(next);
      void realtime?.join(id);
    });
  }, [api, id, realtime]);

  const older = async () => {
    if (!api || !cursor) return;
    try {
      const page = await ruentis.supportHistory(api, id, cursor);
      setEntries((current) => page.items.reduce(upsertEntry, current));
      setCursor(page.hasMore ? page.nextCursor : null);
    } catch (err) {
      setError(errorText(err));
    }
  };

  const lines = useMemo(() => caseLines(entries, notes, !!cursor), [entries, notes, cursor]);
  const knownClientIds = useMemo(() => new Set(entries.map((e) => e.clientMessageId).filter((c): c is string => !!c)), [entries]);
  const onSaved = useCallback((entry: ConversationEntryResponse) => setEntries((current) => receiveEntry(current, entry)), []);
  // Reactions and the like belong to people taking part; before that a long press would only fail.
  const bubble = useMemo(() => {
    const shared = { ...tools.bubble, conversationType: 'website' as const, faces: true };
    return item?.participating ? shared : { ...shared, showActions: () => undefined, toggleReaction: () => undefined, openThread: undefined };
  }, [tools.bubble, item?.participating]);

  if (!user) return <Redirect href="/" />;

  const problem = error ?? loadError;
  const assignee = !item?.assignedTo ? support.unassigned : item.assignedTo.id === user.id ? support.assignedToYou : item.assignedTo.displayName;
  const customer = item?.visitorName ?? support.untitled;
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: customer,
          headerRight: () =>
            item && !gone && (
              <View style={{ flexDirection: 'row', gap: 12 }}>
                <TranslateButton {...tools.translation} />
                <LinkButton title={t.supportManage} onPress={() => router.push({ pathname: '/support/[id]/manage', params: org ? { id, org } : { id } })} />
              </View>
            ),
        }}
      />
      <ConnectionBanner />
      {item && !gone && (
        <View style={{ paddingHorizontal: 12, paddingVertical: 8, gap: 4, borderBottomWidth: 1, borderBottomColor: palette.border }}>
          <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8 }}>
            <View style={{ flex: 1, minWidth: 0 }}>
              {!!item.subject && (
                <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600' }}>
                  {item.subject}
                </Text>
              )}
              <Text numberOfLines={2} style={{ color: palette.muted, fontSize: 13 }}>
                {[item.caseNumber && `#${item.caseNumber}`, support.statuses[item.status], assignee].filter(Boolean).join(' · ')}
              </Text>
            </View>
            {item.status === 'closed' ? (
              <SmallButton title={support.reopen} label={support.reopen} disabled={busy} onPress={() => void change((client) => ruentis.changeCase(client, id, { status: 'open' }))} />
            ) : !item.assignedTo ? (
              <SmallButton primary title={t.supportTake} label={fill(support.claimNamed, { name: customer })} disabled={busy} onPress={() => void change((client) => ruentis.claimCase(client, id))} />
            ) : (
              <SmallButton title={support.markResolved} label={support.markResolved} disabled={busy} onPress={() => void change((client) => ruentis.changeCase(client, id, { status: 'closed' }))} />
            )}
          </View>
          <CaseChips case={item} />
        </View>
      )}
      {problem && (
        <View style={{ paddingHorizontal: 12, paddingVertical: 8 }}>
          <ErrorText>{problem}</ErrorText>
        </View>
      )}
      <TranslationNote {...tools.translation} />
      <FlatList
        inverted
        style={{ flex: 1 }}
        data={lines}
        keyExtractor={(line) => line.id}
        onViewableItemsChanged={tools.translation.onViewableItemsChanged}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListFooterComponent={cursor ? <LinkButton title={support.earlier} onPress={() => void older()} /> : undefined}
        ListEmptyComponent={!loaded && !problem ? <Text style={{ color: palette.muted }}>{t.loading}</Text> : undefined}
        renderItem={({ item: line }: { item: CaseLine }) =>
          line.kind === 'note' ? (
            <Note note={line.note} />
          ) : (
            <MessageBubble
              entry={line.entry}
              mine={line.entry.actor?.id === user.id}
              ours={line.entry.kind === 'message' && !!line.entry.actor && team.has(line.entry.actor.id)}
              userId={user.id}
              actions={bubble}
            />
          )
        }
      />
      {typing && (
        <Text accessibilityLiveRegion="polite" numberOfLines={1} style={{ color: palette.muted, fontSize: 13, fontStyle: 'italic', paddingHorizontal: 14, paddingBottom: 4 }}>
          {typing}
        </Text>
      )}
      <NoticeText>{tools.notice}</NoticeText>
      {item && !gone && (
        <View style={{ borderTopWidth: 1, borderTopColor: mode === 'note' ? palette.noteBorder : palette.border, backgroundColor: mode === 'note' ? palette.note : palette.bg }}>
          <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, paddingHorizontal: 12, paddingTop: 8 }}>
            <View style={{ flexShrink: 1 }}>
              <Choices
                label={support.composerLabel}
                items={[
                  { id: 'reply', name: support.reply },
                  { id: 'note', name: `🔒 ${support.note}` },
                ]}
                value={mode}
                onChange={(next) => setMode(next as 'reply' | 'note')}
              />
            </View>
            {mode === 'reply' && !!org && (
              <Pressable accessibilityRole="button" hitSlop={8} onPress={() => setReplies(true)}>
                <Text style={{ color: palette.primary, fontWeight: '600' }}>{t.supportSaved}</Text>
              </Pressable>
            )}
          </View>
          <View style={{ alignItems: 'flex-start', paddingHorizontal: 14, paddingTop: 6 }}>
            <CaseHelp
              caseId={id}
              onUse={(target, text) => {
                setMode(target);
                if (target === 'reply') setInsert({ text, below: true });
                else setNoteInsert({ text });
              }}
            />
          </View>
          <Text style={{ color: mode === 'note' ? palette.text : palette.muted, fontSize: 12, paddingHorizontal: 14, paddingTop: 6 }}>
            {mode === 'note' ? support.noteHint : item.replyEmail ? fill(support.replyHintEmail, { email: item.replyEmail }) : support.replyHint}
          </Text>
          {/* Kept while a note is written: files may still be on their way. */}
          <View style={mode === 'note' ? { display: 'none' } : undefined}>
            <Composer
              conversationId={id}
              entries={entries}
              conversationType="website"
              candidates={tools.candidates}
              composing={tools.composing}
              onComposingEnd={tools.endComposing}
              knownClientIds={knownClientIds}
              placeholder={support.replyPlaceholder}
              prepare={takePart}
              insert={insert}
              onSaved={onSaved}
              onError={setError}
              onNotice={tools.notify}
            />
          </View>
          {mode === 'note' && (
            <NoteComposer
              caseId={id}
              insert={noteInsert}
              onInserted={() => setNoteInsert(null)}
              onSaved={(note) => setNotes((current) => [...current.filter((n) => n.id !== note.id), note])}
              onError={setError}
            />
          )}
        </View>
      )}
      <View style={{ paddingBottom: insets.bottom }}>
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
      <MessageActions entry={tools.selected} userId={tools.userId} pinnedFileIds={tools.pinnedFileIds} handlers={tools.handlers} onClose={tools.closeActions} />
      <TimeSheet title={planningTexts.remindMe} visible={!!tools.reminding} onPick={tools.remindAt} onClose={tools.closeReminding} />
      <SafetySheet target={tools.safety} onClose={tools.closeSafety} />
      {!!org && (
        <SavedReplies
          organizationId={org}
          visible={replies}
          onClose={() => setReplies(false)}
          onPick={(body) => {
            setReplies(false);
            setInsert({ text: fillSavedReply(body, { customer, agent: user.displayName, caseNumber: item?.caseNumber }) });
          }}
        />
      )}
    </KeyboardAvoidingView>
  );
}

/** For the team only: across the whole width and in its own colour, unlike anything the customer sees. */
function Note({ note }: { note: SupportNoteResponse }) {
  const palette = usePalette();
  return (
    <View style={{ gap: 4, padding: 10, borderRadius: 8, borderWidth: 1, borderColor: palette.noteBorder, backgroundColor: palette.note }}>
      <Text style={{ color: palette.text, fontSize: 12, fontWeight: '700' }}>{`🔒 ${support.note} · ${namedWithBot(note.author?.displayName ?? t.someone, note.author)}`}</Text>
      <RichText text={note.body} />
      <Text style={{ color: palette.muted, fontSize: 11, alignSelf: 'flex-end' }}>{formatTime(note.createdAtUtc)}</Text>
    </View>
  );
}
