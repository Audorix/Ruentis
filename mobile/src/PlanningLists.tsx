import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState, type ReactElement, type ReactNode } from 'react';
import { FlatList, KeyboardAvoidingView, Platform, Pressable, RefreshControl, Text, TextInput, View } from 'react-native';
import { useHeaderHeight } from 'expo-router/react-navigation';
import type { ConversationEntryResponse, ConversationSummaryResponse, SavedItemResponse } from '@contracts';
import type { ApiClient } from './api/client';
import { ruentis, type ScheduledMessageResponse } from './api/ruentis';
import { isHidden } from './blocking';
import { TimeSheet } from './chat/TimeSheet';
import { ErrorText, LinkButton, OutlineButton } from './components';
import { errorText, failureText, fileCount, fill, formatTime, hiddenText, messageText, namedWithBot, planningTexts as texts, savedTexts, sessionTime, t } from './i18n';
import { conversationName, excerpt, messageTarget } from './search';
import { useSession } from './session';
import { usePalette } from './theme';

/** Phase 145: the lists of Activity that are only yours: reminders, scheduled messages and saved messages. */

const placeOf = (type: string | null, title: string | null) =>
  type === 'direct' ? t.directMessage : title ? conversationName({ type: type as ConversationSummaryResponse['type'], title, counterpart: null }) : t.someone;

/** Loads a list when it is shown, and again when it changed on this or another device. */
function useLive<T>(load: (api: ApiClient) => Promise<T>, kind: 'scheduled' | 'reminders' | null) {
  const { api, realtime } = useSession();
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const reload = useCallback(async () => {
    if (!api) return;
    try {
      setData(await load(api));
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api, load]);
  useFocusEffect(useCallback(() => void reload(), [reload]));
  useEffect(() => {
    if (!realtime) return;
    const offs = [
      realtime.onPlanning((event) => event.kind === kind && void reload()),
      realtime.onReminderDue(() => kind === 'reminders' && void reload()),
      realtime.onReconnected(() => void reload()),
    ];
    return () => offs.forEach((off) => off());
  }, [realtime, kind, reload]);
  /** Runs a change, then shows the list as the server has it. True when it worked. */
  const act = async (action: (api: ApiClient) => Promise<unknown>) => {
    if (!api) return false;
    try {
      await action(api);
    } catch (err) {
      setError(errorText(err));
      return false;
    }
    await reload();
    return true;
  };
  return { data, setData, error, setError, reload, act };
}

function List<T>({ items, keyOf, intro, empty, error, reload, footer, render }: {
  items: readonly T[] | null;
  keyOf: (item: T) => string;
  intro: string;
  empty: string;
  error: string | null;
  reload: () => Promise<void>;
  footer?: ReactElement | undefined;
  render: (item: T) => ReactElement;
}) {
  const palette = usePalette();
  const headerHeight = useHeaderHeight();
  const [refreshing, setRefreshing] = useState(false);
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={headerHeight} style={{ flex: 1 }}>
      <FlatList
        data={items ?? []}
        keyExtractor={keyOf}
        keyboardShouldPersistTaps="handled"
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void reload().finally(() => setRefreshing(false));
            }}
          />
        }
        ListHeaderComponent={
          <View style={{ paddingHorizontal: 16, paddingTop: 12, gap: 8 }}>
            <Text style={{ color: palette.muted }}>{intro}</Text>
            {error && <ErrorText>{error}</ErrorText>}
          </View>
        }
        ListEmptyComponent={error ? undefined : <Text style={{ color: palette.muted, padding: 16 }}>{items === null ? t.loading : empty}</Text>}
        ListFooterComponent={footer}
        renderItem={({ item }) => render(item)}
      />
    </KeyboardAvoidingView>
  );
}

function Row({ children }: { children: ReactNode }) {
  const palette = usePalette();
  return <View style={{ paddingHorizontal: 16, paddingVertical: 12, gap: 4, borderBottomWidth: 1, borderBottomColor: palette.border }}>{children}</View>;
}

const Buttons = ({ children }: { children: ReactNode }) => <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 20 }}>{children}</View>;

/** Somebody's message with where it was written; opens it there. */
function MessageRow({ conversationId, type, title, entry, when, due, children }: {
  conversationId: string;
  type: string;
  title: string | null;
  entry: ConversationEntryResponse;
  when: string;
  due?: boolean;
  children: ReactNode;
}) {
  const palette = usePalette();
  const { blocked } = useSession();
  const text = entry.deletedAtUtc ? t.deleted : isHidden(blocked, type as ConversationSummaryResponse['type'], entry.actor) ? hiddenText.hidden : excerpt(entry.body ?? '', []) || t.fileOnly;
  return (
    <Row>
      <Pressable accessibilityRole="button" onPress={() => router.push(messageTarget(conversationId, entry))} style={{ gap: 4 }}>
        <Text style={{ color: due ? palette.primary : palette.muted, fontSize: 13, fontWeight: due ? '700' : '400' }}>{when}</Text>
        <Text numberOfLines={1} style={{ color: palette.text }}>
          <Text style={{ fontWeight: '700' }}>{namedWithBot(entry.actor?.displayName ?? t.someone, entry.actor)}</Text>
          <Text style={{ color: palette.muted }}>
            {' · '}
            {placeOf(type, title)}
            {entry.threadRootId ? ` · ${t.inThread}` : ''}
          </Text>
        </Text>
        <Text numberOfLines={3} style={{ color: palette.text }}>
          {text}
        </Text>
      </Pressable>
      <Buttons>{children}</Buttons>
    </Row>
  );
}

export function ReminderList() {
  const { data, error, reload, act } = useLive(ruentis.reminders, 'reminders');
  return (
    <List
      items={data}
      keyOf={(r) => r.id}
      intro={texts.remindersIntro}
      empty={t.remindersEmpty}
      error={error}
      reload={reload}
      render={(r) => (
        <MessageRow
          conversationId={r.conversationId}
          type={r.conversationType}
          title={r.conversationTitle}
          entry={r.entry}
          due={r.status === 'due'}
          when={r.status === 'due' ? `${texts.due} · ${sessionTime(r.remindAtUtc)}` : fill(texts.remindsAt, { time: sessionTime(r.remindAtUtc) })}
        >
          <LinkButton title={r.status === 'due' ? texts.markDone : texts.cancelReminder} onPress={() => void act((api) => ruentis.removeReminder(api, r.id))} />
        </MessageRow>
      )}
    />
  );
}

export function SavedList() {
  const { api } = useSession();
  const { data, setData, error, setError, reload, act } = useLive(ruentis.saved, null);
  const older = async () => {
    if (!api || !data?.nextCursor) return;
    try {
      const page = await ruentis.saved(api, data.nextCursor);
      setData((current) => current && { ...page, items: [...current.items, ...page.items.filter((i) => !current.items.some((x) => x.entry.id === i.entry.id))] });
    } catch (err) {
      setError(errorText(err));
    }
  };
  return (
    <List<SavedItemResponse>
      items={data?.items ?? null}
      keyOf={(s) => s.entry.id}
      intro={savedTexts.intro}
      empty={t.savedEmpty}
      error={error}
      reload={reload}
      footer={data?.hasMore ? <LinkButton title={savedTexts.older} onPress={() => void older()} /> : undefined}
      render={(s) => (
        <MessageRow conversationId={s.conversationId} type={s.conversationType} title={s.conversationTitle} entry={s.entry} when={formatTime(s.entry.createdAtUtc)}>
          <LinkButton title={savedTexts.unsave} onPress={() => void act((client) => ruentis.setSaved(client, s.conversationId, s.entry.id, false))} />
        </MessageRow>
      )}
    />
  );
}

export function ScheduledList() {
  const { data, error, reload, act } = useLive(ruentis.scheduled, 'scheduled');
  const [editing, setEditing] = useState<string | null>(null);
  return (
    <List
      items={data}
      keyOf={(s) => s.id}
      intro={texts.scheduledIntro}
      empty={t.scheduledEmpty}
      error={error}
      reload={reload}
      render={(s) =>
        editing === s.id && s.status === 'pending' ? (
          <EditScheduled
            item={s}
            onCancel={() => setEditing(null)}
            onSave={async (body, at) => {
              if (await act((api) => ruentis.changeScheduled(api, s.id, body, at.toISOString()))) setEditing(null);
            }}
          />
        ) : (
          <ScheduledRow item={s} onEdit={() => setEditing(s.id)} onRemove={() => void act((api) => ruentis.removeScheduled(api, s.id))} />
        )
      }
    />
  );
}

function ScheduledRow({ item, onEdit, onRemove }: { item: ScheduledMessageResponse; onEdit: () => void; onRemove: () => void }) {
  const palette = usePalette();
  const { copy } = useSession();
  // The server does not say who a direct chat is with; the phone's own chat list does.
  const known = copy.list()?.find((c) => c.id === item.conversationId);
  const failed = item.status === 'failed';
  const open = () =>
    router.push(
      item.threadRootId
        ? { pathname: '/conversations/[id]/thread/[messageId]', params: { id: item.conversationId, messageId: item.threadRootId } }
        : { pathname: '/conversations/[id]', params: { id: item.conversationId } },
    );
  return (
    <Row>
      <Text style={{ color: failed ? palette.danger : palette.muted, fontSize: 13 }}>{failed ? failureText(item.failureCode) : fill(texts.sendsAt, { time: sessionTime(item.sendAtUtc) })}</Text>
      <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '700' }}>
        {known ? conversationName(known) : placeOf(item.conversationType, item.conversationTitle)}
        {item.threadRootId ? <Text style={{ color: palette.muted, fontWeight: '400' }}> · {t.inThread}</Text> : null}
      </Text>
      {!!item.body && (
        <Text numberOfLines={4} selectable={failed} style={{ color: palette.text }}>
          {excerpt(item.body, [], 300)}
        </Text>
      )}
      {item.fileCount > 0 && <Text style={{ color: palette.muted }}>📎 {fileCount(item.fileCount)}</Text>}
      <Buttons>
        {!failed && <LinkButton title={messageText('edit')} onPress={onEdit} />}
        <LinkButton title={texts.openConversation} onPress={open} />
        <LinkButton title={failed ? texts.remove : texts.cancelScheduled} onPress={onRemove} />
      </Buttons>
    </Row>
  );
}

function EditScheduled({ item, onSave, onCancel }: { item: ScheduledMessageResponse; onSave: (body: string, at: Date) => Promise<void>; onCancel: () => void }) {
  const palette = usePalette();
  const [body, setBody] = useState(item.body);
  const [at, setAt] = useState(() => new Date(item.sendAtUtc));
  const [choosing, setChoosing] = useState(false);
  const [busy, setBusy] = useState(false);
  const save = () => {
    if (busy || (!body.trim() && item.fileCount === 0)) return;
    setBusy(true);
    void onSave(body.trim(), at).finally(() => setBusy(false));
  };
  return (
    <Row>
      <TextInput
        accessibilityLabel={messageText('editing')}
        multiline
        value={body}
        onChangeText={setBody}
        style={{ minHeight: 64, maxHeight: 200, textAlignVertical: 'top', borderWidth: 1, borderColor: palette.border, borderRadius: 10, padding: 10, color: palette.text, backgroundColor: palette.surface, fontSize: 16 }}
      />
      <OutlineButton title={fill(texts.sendsAt, { time: sessionTime(at.toISOString()) })} onPress={() => setChoosing(true)} />
      <Buttons>
        <LinkButton title={messageText('save')} onPress={save} />
        <LinkButton title={t.cancel} onPress={onCancel} />
      </Buttons>
      <TimeSheet title={texts.sendLater} visible={choosing} start={at} days={30} onPick={setAt} onClose={() => setChoosing(false)} />
    </Row>
  );
}
