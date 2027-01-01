import { Stack, useLocalSearchParams, useNavigation, usePreventRemove } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Alert, FlatList, KeyboardAvoidingView, Platform, Pressable, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { TranscriptLine, TranscriptMark, VoiceTranscript } from '@contracts';
import { ruentis } from '@/api/ruentis';
import { AudioPlayer } from '@/chat/AudioPlayer';
import { playback, usePlaying } from '@/chat/player';
import { showFile } from '@/chat/showFile';
import { downloadFile, openAttachment, type OpenableFile } from '@/files';
import { LinkButton, PrimaryButton } from '@/components';
import { errorText, formatTime, t, transcriptLabel, transcriptText } from '@/i18n';
import { formatDuration } from '@/mediaRules';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Phase 93: the text of a recording or video. A line leads to what was said. Phase 94: here it is corrected and approved. */
export default function TranscriptScreen() {
  const params = useLocalSearchParams<{ file: string }>();
  const file = useMemo(() => JSON.parse(params.file) as OpenableFile, [params.file]);
  const { api } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const playing = usePlaying(file.id);
  const navigation = useNavigation();
  const [found, setFound] = useState<VoiceTranscript | null>(null);
  const [editing, setEditing] = useState(false);
  const [changed, setChanged] = useState(false);
  const [busy, setBusy] = useState(false);
  // What is typed stays here, because lines off the screen give up their fields.
  const texts = useRef<string[]>([]);
  const [error, setError] = useState<string | null>(null);
  const fail = useCallback((err: unknown) => setError(errorText(err)), []);
  const look = useCallback(() => {
    if (!api) return;
    setError(null);
    ruentis.transcript(api, file.id).then(setFound, fail);
  }, [api, file.id, fail]);
  useEffect(look, [look]);
  const discard = useCallback(
    (leave: () => void) =>
      Alert.alert(transcriptText('discardTitle'), transcriptText('discardText'), [
        { text: t.cancel, style: 'cancel' },
        { text: transcriptText('discard'), style: 'destructive', onPress: leave },
      ]),
    [],
  );
  usePreventRemove(editing && changed, ({ data }) => discard(() => navigation.dispatch(data.action)));
  if (!api) return null;

  // A voice note has one text and no times.
  const timed = !!found?.lines;
  const lines: TranscriptLine[] | null = found && (found.lines ?? (found.text || editing ? [{ start: 0, end: 0, text: found.text ?? '' }] : []));
  const review = found?.review;
  const send = (work: () => Promise<VoiceTranscript>) => {
    setBusy(true);
    setError(null);
    work()
      .then((answer) => {
        setChanged(false);
        setEditing(false);
        setFound(answer);
      }, fail)
      .finally(() => setBusy(false));
  };
  const save = (approve: boolean) =>
    send(() => ruentis.correctTranscript(api, file.id, { revision: review!.revision, approve, ...(timed ? { lines: texts.current } : { text: texts.current[0]! }) }));
  const edit = () => {
    texts.current = timed ? found!.lines!.map((l) => l.text) : [found!.text ?? ''];
    setError(null);
    setEditing(true);
  };
  const close = () => {
    const leave = () => {
      setChanged(false);
      setEditing(false);
      look(); // Somebody else may have changed it meanwhile.
    };
    if (changed) discard(leave);
    else leave();
  };
  const mark = (key: 'correctedBy' | 'approvedBy', done: TranscriptMark | null | undefined) =>
    done ? transcriptText(key, { name: done.by?.displayName ?? t.someone, date: formatTime(done.at) }) : null;
  const status = review?.approved ? 'approved' : review?.corrected ? 'corrected' : null;
  const marks = [mark('correctedBy', review?.corrected), mark('approvedBy', review?.approved)].filter(Boolean).join(' · ');

  const video = file.kind === 'video';
  const load = () => downloadFile(api, file);
  const goTo = (line: TranscriptLine) => void (video ? showFile(api, file, [file], line.start) : playback.playFrom(file.id, line.start, load)).catch(fail);
  const sections = (lines ?? []).reduce((most, line) => Math.max(most, line.section ?? 0), 0);
  const speaker = (line: TranscriptLine) =>
    sections > 1 ? transcriptText('speakerInPart', { name: line.speaker!, part: String(line.section) }) : transcriptText('speaker', { name: line.speaker! });
  const now = playing?.state === 'playing' ? playing.position : -1;
  const small = { color: palette.muted, fontSize: 12 };
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1, backgroundColor: palette.bg }}>
      <Stack.Screen options={{ title: file.fileName }} />
      {!video && (
        <View style={{ padding: 12, alignItems: 'center' }}>
          <AudioPlayer id={file.id} name={file.fileName} load={load} onOpen={() => void openAttachment(api, file, t.openWith).catch(fail)} onError={fail} />
        </View>
      )}
      {error && (
        <View style={{ padding: 16, gap: 8 }}>
          <Text accessibilityRole="alert" style={{ color: palette.danger }}>
            {error}
          </Text>
          {lines === null && (
            <Pressable accessibilityRole="button" hitSlop={8} onPress={look}>
              <Text style={{ color: palette.primary, fontWeight: '600' }}>{transcriptText('retry')}</Text>
            </Pressable>
          )}
        </View>
      )}
      {lines === null ? (
        !error && <ActivityIndicator accessibilityLabel={t.loading} style={{ padding: 24 }} color={palette.primary} />
      ) : (
        <FlatList
          data={lines}
          extraData={editing}
          keyboardShouldPersistTaps="handled"
          keyExtractor={(_, i) => String(i)}
          contentContainerStyle={{ paddingBottom: insets.bottom + 16 }}
          ListHeaderComponent={
            <View style={{ paddingHorizontal: 16, paddingVertical: 8, gap: 4 }}>
              <Text style={small}>
                {editing
                  ? `${transcriptText('hint')}${timed ? ` ${transcriptText('linesHint')}` : ''}`
                  : `${lines.length ? transcriptLabel(status) : transcriptText('nothing')}${sections > 1 ? ` · ${transcriptText('partsHint')}` : ''}`}
              </Text>
              {!editing && !!marks && <Text style={small}>{marks}</Text>}
              {!editing && review?.canCorrect && (
                <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 16 }}>
                  <LinkButton title={transcriptText('correct')} onPress={edit} />
                  <LinkButton
                    title={transcriptText(review.approved ? 'withdraw' : 'approve')}
                    onPress={() => !busy && send(() => ruentis.approveTranscript(api, file.id, review.revision, !review.approved))}
                  />
                </View>
              )}
            </View>
          }
          renderItem={({ item, index }) => {
            const current = now >= item.start && now < (lines[index + 1]?.start ?? Infinity);
            const name = item.speaker ? `${speaker(item)}: ` : '';
            if (editing) {
              return (
                <View style={{ paddingHorizontal: 16, paddingVertical: 6, gap: 4 }}>
                  {timed && (
                    <Pressable accessibilityRole="button" accessibilityLabel={transcriptText('playFrom', { time: formatDuration(item.start) })} hitSlop={8} onPress={() => goTo(item)}>
                      <Text style={{ color: palette.primary, fontVariant: ['tabular-nums'] }}>
                        {formatDuration(item.start)} {item.speaker ? speaker(item) : ''}
                      </Text>
                    </Pressable>
                  )}
                  <Field
                    label={timed ? transcriptText('lineAt', { time: formatDuration(item.start) }) : transcriptText('labelCorrected')}
                    text={texts.current[index] ?? ''}
                    maxLength={timed ? 5000 : 50000}
                    onChange={(text) => {
                      texts.current[index] = text;
                      setChanged(true);
                    }}
                  />
                </View>
              );
            }
            if (!timed) {
              return (
                <Text selectable style={{ paddingHorizontal: 16, paddingVertical: 8, color: palette.text, fontSize: 16 }}>
                  {item.text}
                </Text>
              );
            }
            return (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`${name}${item.text}`}
                accessibilityHint={transcriptText('playFrom', { time: formatDuration(item.start) })}
                accessibilityState={{ selected: current }}
                onPress={() => goTo(item)}
                style={{ flexDirection: 'row', gap: 12, paddingHorizontal: 16, paddingVertical: 8, backgroundColor: current ? palette.border : undefined }}
              >
                <Text style={{ color: palette.primary, minWidth: 48, fontVariant: ['tabular-nums'] }}>{formatDuration(item.start)}</Text>
                <Text style={{ flex: 1, color: palette.text, fontSize: 16 }}>
                  {!!name && <Text style={{ fontWeight: '600' }}>{name}</Text>}
                  {item.text}
                </Text>
              </Pressable>
            );
          }}
        />
      )}
      {editing && (
        <View style={{ flexDirection: 'row', alignItems: 'center', columnGap: 16, paddingHorizontal: 16, paddingTop: 8, paddingBottom: insets.bottom + 8, borderTopWidth: 1, borderTopColor: palette.border }}>
          <View style={{ flex: 1 }}>
            <PrimaryButton title={transcriptText('saveAndApprove')} busy={busy} onPress={() => save(true)} />
          </View>
          <LinkButton title={transcriptText('save')} onPress={() => !busy && save(false)} />
          <LinkButton title={transcriptText('cancel')} onPress={() => !busy && close()} />
        </View>
      )}
    </KeyboardAvoidingView>
  );
}

/** Keeps its own text: the one it began with must not change while somebody types, or the phone puts it back and loses letters. */
function Field({ label, text, maxLength, onChange }: { label: string; text: string; maxLength: number; onChange: (text: string) => void }) {
  const palette = usePalette();
  const [start] = useState(text);
  return (
    <TextInput
      accessibilityLabel={label}
      defaultValue={start}
      maxLength={maxLength}
      multiline
      onChangeText={onChange}
      style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface, fontSize: 16 }}
    />
  );
}
