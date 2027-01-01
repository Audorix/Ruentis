import { Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, FlatList, Pressable, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { TranscriptLine } from '@contracts';
import { ruentis } from '@/api/ruentis';
import { AudioPlayer } from '@/chat/AudioPlayer';
import { playback, usePlaying } from '@/chat/player';
import { showFile } from '@/chat/showFile';
import { downloadFile, openAttachment, type OpenableFile } from '@/files';
import { errorText, t, transcriptText } from '@/i18n';
import { formatDuration } from '@/mediaRules';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Phase 93: the text of a long recording or video. A line leads to what was said. */
export default function TranscriptScreen() {
  const params = useLocalSearchParams<{ file: string }>();
  const file = useMemo(() => JSON.parse(params.file) as OpenableFile, [params.file]);
  const { api } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const playing = usePlaying(file.id);
  const [lines, setLines] = useState<TranscriptLine[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const fail = useCallback((err: unknown) => setError(errorText(err)), []);
  const look = useCallback(() => {
    if (!api) return;
    setError(null);
    ruentis.transcript(api, file.id).then((found) => setLines(found.lines ?? []), fail);
  }, [api, file.id, fail]);
  useEffect(look, [look]);
  if (!api) return null;

  const video = file.kind === 'video';
  const load = () => downloadFile(api, file);
  const goTo = (line: TranscriptLine) => void (video ? showFile(api, file, [file], line.start) : playback.playFrom(file.id, line.start, load)).catch(fail);
  const sections = (lines ?? []).reduce((most, line) => Math.max(most, line.section ?? 0), 0);
  const speaker = (line: TranscriptLine) =>
    sections > 1 ? transcriptText('speakerInPart', { name: line.speaker!, part: String(line.section) }) : transcriptText('speaker', { name: line.speaker! });
  const now = playing?.state === 'playing' ? playing.position : -1;
  const small = { color: palette.muted, fontSize: 12 };
  return (
    <View style={{ flex: 1, backgroundColor: palette.bg }}>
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
          keyExtractor={(_, i) => String(i)}
          contentContainerStyle={{ paddingBottom: insets.bottom + 16 }}
          ListHeaderComponent={
            <Text style={{ ...small, paddingHorizontal: 16, paddingVertical: 8 }}>
              {transcriptText(lines.length ? 'label' : 'nothing')}
              {sections > 1 ? ` ${transcriptText('partsHint')}` : ''}
            </Text>
          }
          renderItem={({ item, index }) => {
            const current = now >= item.start && now < (lines[index + 1]?.start ?? Infinity);
            const name = item.speaker ? `${speaker(item)}: ` : '';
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
    </View>
  );
}
