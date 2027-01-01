import { Stack, useLocalSearchParams, useNavigation, usePreventRemove } from 'expo-router';
import * as SecureStore from 'expo-secure-store';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Alert, KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { MeetingNotesResponse, NoteItem, TranscriptMark } from '@contracts';
import { ApiError } from '@/api/client';
import { ruentis } from '@/api/ruentis';
import { AudioPlayer } from '@/chat/AudioPlayer';
import { GrowingField } from '@/chat/GrowingField';
import { addItem, notesLists, readDraft, startDraft, type NotesDraft } from '@/chat/notesDraft';
import { playback } from '@/chat/player';
import { showFile } from '@/chat/showFile';
import { LinkButton, PrimaryButton } from '@/components';
import { downloadFile, openAttachment, type OpenableFile } from '@/files';
import { errorText, formatTime, notesAddText, notesText, receiverText, t, transcriptText } from '@/i18n';
import { formatDuration } from '@/mediaRules';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Phase 95: notes of a recorded meeting. Everybody reads shared ones; whoever may correct the transcript has them written, corrects and shares them. */
export default function NotesScreen() {
  const params = useLocalSearchParams<{ file: string }>();
  const file = useMemo(() => JSON.parse(params.file) as OpenableFile, [params.file]);
  const { api, user } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const navigation = useNavigation();
  const [found, setFound] = useState<MeetingNotesResponse | null>(null);
  const [draft, setDraft] = useState<NotesDraft | null>(null);
  const [changed, setChanged] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const fail = useCallback((err: unknown) => setError(errorText(err)), []);
  // Of two answers, the one that was asked for last counts.
  const asked = useRef(0);
  const look = useCallback(() => {
    if (!api) return;
    const mine = ++asked.current;
    ruentis.notes(api, file.id).then(
      (answer) => {
        if (mine !== asked.current) return;
        setError(null);
        setFound(answer);
      },
      (err) => mine === asked.current && fail(err),
    );
  }, [api, fail, file.id]);
  useEffect(look, [look]);
  const waiting = found?.state === 'waiting' || found?.state === 'running';
  useEffect(() => {
    if (!waiting) return;
    const timer = setInterval(look, 2000);
    return () => clearInterval(timer);
  }, [look, waiting]);
  const ask = useCallback(
    (title: string, text: string, action: string, go: () => void, destructive = true) =>
      Alert.alert(title, text, [
        { text: t.cancel, style: 'cancel' },
        { text: action, style: destructive ? 'destructive' : 'default', onPress: go },
      ]),
    [],
  );
  const discard = (leave: () => void) => ask(transcriptText('discardTitle'), notesText('discardText'), transcriptText('discard'), leave);
  usePreventRemove(draft !== null && changed, ({ data }) => discard(() => navigation.dispatch(data.action)));
  if (!api) return null;

  const send = (work: () => Promise<MeetingNotesResponse>) => {
    asked.current++;
    setBusy(true);
    setError(null);
    work()
      .then((answer) => {
        setChanged(false);
        setDraft(null);
        setFound(answer);
      }, fail)
      .finally(() => setBusy(false));
  };
  const write = async () => {
    const receiver = receiverText(found?.receiver ?? null);
    const key = `ruentis.notes.${user?.id}`;
    const go = () => send(() => ruentis.writeNotes(api, file.id));
    if ((await SecureStore.getItemAsync(key).catch(() => null)) === receiver) return go();
    ask(notesText('consentTitle'), notesText('consentText', { receiver }), notesText('write'), () => {
      void SecureStore.setItemAsync(key, receiver).catch(() => undefined);
      go();
    }, false);
  };
  const close = () => {
    const leave = () => {
      setChanged(false);
      setDraft(null);
      setError(null);
      look(); // Somebody else may have changed them meanwhile.
    };
    if (changed) discard(leave);
    else leave();
  };
  const remove = () =>
    ask(notesText('deleteTitle'), notesText('deleteText'), notesText('delete'), () =>
      send(async () => {
        await ruentis.deleteNotes(api, file.id, found!.revision);
        return ruentis.notes(api, file.id);
      }));

  const video = file.kind === 'video';
  const load = () => downloadFile(api, file);
  const goTo = (start: number) => void (video ? showFile(api, file, [file], start) : playback.playFrom(file.id, start, load)).catch(fail);
  const mark = (key: 'editedBy' | 'sharedBy', done: TranscriptMark | null) => (done ? notesText(key, { name: done.by?.displayName ?? t.someone, date: formatTime(done.at) }) : null);
  const small = { color: palette.muted, fontSize: 12 };
  const heading = { color: palette.text, fontSize: 16, fontWeight: '600' as const };
  const moments = (item: NoteItem) =>
    item.moments.length > 0 && (
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 16 }}>
        {item.moments.map((start) => (
          <Pressable key={start} accessibilityRole="button" accessibilityLabel={transcriptText('playFrom', { time: formatDuration(start) })} hitSlop={8} onPress={() => goTo(start)}>
            <Text style={{ color: palette.primary, fontVariant: ['tabular-nums'], paddingVertical: 4 }}>{formatDuration(start)}</Text>
          </Pressable>
        ))}
      </View>
    );
  const done = found?.state === 'done' ? found : null;
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1, backgroundColor: palette.bg }}>
      <Stack.Screen options={{ title: notesText('title') }} />
      {!video && (
        <View style={{ padding: 12, alignItems: 'center' }}>
          <AudioPlayer id={file.id} name={file.fileName} load={load} onOpen={() => void openAttachment(api, file, t.openWith).catch(fail)} onError={fail} />
        </View>
      )}
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 12, paddingBottom: insets.bottom + 16 }}>
        {error && (
          <Text accessibilityRole="alert" style={{ color: palette.danger }}>
            {error}
          </Text>
        )}
        {!found && !error && <ActivityIndicator accessibilityLabel={t.loading} color={palette.primary} />}
        {!found && error && <LinkButton title={transcriptText('retry')} onPress={look} />}
        {draft ? (
          <>
            <Text style={small}>{notesText('hint')}</Text>
            {notesLists.map((list) => (
              <View key={list} style={{ gap: 8 }}>
                <Text style={heading}>{notesText(list)}</Text>
                {draft[list].map((item, i) => (
                  <View key={i} style={{ gap: 4 }}>
                    {list === 'tasks' && (
                      <GrowingField label={notesText('whoOf', { number: String(i + 1) })} placeholder={notesText('who')} text={item.who ?? ''} maxLength={200} onChange={(who) => { item.who = who; setChanged(true); }} />
                    )}
                    <GrowingField label={`${notesText(list)} ${i + 1}`} text={item.text} maxLength={2000} onChange={(text) => { item.text = text; setChanged(true); }} />
                    {moments(item)}
                  </View>
                ))}
                {draft[list].length < 100 && <LinkButton title={notesAddText(list)} onPress={() => { setDraft(addItem(draft, list)); setChanged(true); }} />}
              </View>
            ))}
          </>
        ) : done ? (
          <>
            <Text style={small}>{[notesText(done.shared ? 'label' : 'draft'), mark('editedBy', done.edited), mark('sharedBy', done.shared)].filter(Boolean).join(' · ')}</Text>
            {notesLists.every((list) => !done[list]?.length) && <Text style={{ color: palette.text }}>{notesText('empty')}</Text>}
            {notesLists.filter((list) => done[list]?.length).map((list) => (
              <View key={list} style={{ gap: 8 }}>
                <Text accessibilityRole="header" style={heading}>{notesText(list)}</Text>
                {done[list]!.map((item, i) => (
                  <View key={i}>
                    <Text selectable style={{ color: palette.text, fontSize: 16 }}>
                      {'• '}
                      {!!item.who && <Text style={{ fontWeight: '600' }}>{item.who}: </Text>}
                      {item.text}
                    </Text>
                    {moments(item)}
                  </View>
                ))}
              </View>
            ))}
            {done.canEdit && (
              <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 16 }}>
                <LinkButton title={notesText(done.shared ? 'edit' : 'correct')} onPress={() => { setError(null); setDraft(startDraft(done)); }} />
                {done.shared
                  ? <LinkButton title={notesText('takeBack')} onPress={() => !busy && send(() => ruentis.saveNotes(api, file.id, readDraft(startDraft(done), false)))} />
                  : <LinkButton title={notesText('delete')} onPress={() => !busy && remove()} />}
              </View>
            )}
          </>
        ) : waiting && found ? (
          <View style={{ gap: 8 }}>
            <Text accessibilityLiveRegion="polite" style={{ color: palette.text }}>
              {found.state === 'running' ? notesText('running') : found.nextAttemptAt ? transcriptText('again', { time: formatTime(found.nextAttemptAt) }) : transcriptText('waiting')}
            </Text>
            {found.canCancel && <LinkButton title={transcriptText('cancel')} onPress={() => !busy && send(() => ruentis.cancelNotes(api, file.id))} />}
          </View>
        ) : found ? (
          <>
            {found.state === 'failed' && found.error && !error && (
              <Text accessibilityRole="alert" style={{ color: palette.danger }}>
                {notesText('failed')} {errorText(new ApiError('http', { status: 409, code: found.error }))}
              </Text>
            )}
            {found.canWrite
              ? <PrimaryButton title={found.state === 'failed' ? transcriptText('retry') : notesText('write')} busy={busy} onPress={() => void write()} />
              : found.state !== 'failed' && <Text style={{ color: palette.text }}>{notesText('gone')}</Text>}
          </>
        ) : null}
      </ScrollView>
      {draft && found && (
        <View style={{ flexDirection: 'row', alignItems: 'center', columnGap: 16, paddingHorizontal: 16, paddingTop: 8, paddingBottom: insets.bottom + 8, borderTopWidth: 1, borderTopColor: palette.border }}>
          <View style={{ flex: 1 }}>
            <PrimaryButton title={notesText(found.shared ? 'saveShared' : 'share')} busy={busy} onPress={() => send(() => ruentis.saveNotes(api, file.id, readDraft(draft, true)))} />
          </View>
          {!found.shared && <LinkButton title={notesText('save')} onPress={() => !busy && send(() => ruentis.saveNotes(api, file.id, readDraft(draft, false)))} />}
          <LinkButton title={transcriptText('cancel')} onPress={() => !busy && close()} />
        </View>
      )}
    </KeyboardAvoidingView>
  );
}
