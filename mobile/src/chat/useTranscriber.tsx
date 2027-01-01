import { router } from 'expo-router';
import * as SecureStore from 'expo-secure-store';
import { useCallback, useEffect, useMemo, useReducer } from 'react';
import { Alert, Pressable, Text, View } from 'react-native';
import type { ConversationEntryResponse, MessageAttachmentResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { ruentis } from '@/api/ruentis';
import { errorText, formatTime, notesText, receiverText, t, transcriptLabel, transcriptText } from '@/i18n';
import type { OpenableFile } from '@/files';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { Transcriber } from './transcriber';

/** Voice notes of a conversation as text, and asking the person before one goes to a receiver for the first time. */
export function useTranscriber(conversationId: string, entries: readonly ConversationEntryResponse[]) {
  const { api, user } = useSession();
  const [version, changed] = useReducer((n: number) => n + 1, 0);
  const userId = user?.id;
  const transcriber = useMemo(
    () =>
      new Transcriber(
        {
          check: async () => (api ? await ruentis.transcription(api, conversationId) : null),
          find: (id) => ruentis.transcript(api!, id),
          ask: (id) => ruentis.askForTranscript(api!, id),
          cancel: (id) => ruentis.cancelTranscript(api!, id),
        },
        changed,
      ),
    [api, conversationId],
  );
  useEffect(() => () => transcriber.stop(), [transcriber]);
  const wanted = entries.some((e) => !e.deletedAtUtc && e.attachments?.some((a) => (a.kind === 'audio' || a.kind === 'video') && (a.transcript == null ? !a.hasTranscript : e.actor?.id !== userId)));
  useEffect(() => {
    if (wanted) void transcriber.check();
  }, [transcriber, wanted]);

  const ask = useCallback(
    async (attachmentId: string) => {
      const receiver = receiverText(transcriber.state?.receiver ?? null);
      // SecureStore keys allow only letters, digits, ".", "-" and "_".
      const key = `ruentis.transcription.${userId}`;
      if ((await SecureStore.getItemAsync(key).catch(() => null)) !== receiver) {
        const yes = await new Promise<boolean>((resolve) =>
          Alert.alert(transcriptText('consentTitle'), transcriptText('consentText', { receiver }), [
            { text: t.cancel, style: 'cancel', onPress: () => resolve(false) },
            { text: transcriptText('action'), onPress: () => resolve(true) },
          ], { cancelable: true, onDismiss: () => resolve(false) }),
        );
        if (!yes) return;
        await SecureStore.setItemAsync(key, receiver).catch(() => undefined);
      }
      await transcriber.ask(attachmentId);
    },
    [transcriber, userId],
  );
  // A new object after every change, so that messages are drawn again.
  return useMemo(() => ({ transcriber, ask: (id: string) => void ask(id), version }), [ask, transcriber, version]);
}

export type Transcription = ReturnType<typeof useTranscriber>;

const paramsOf = ({ id, fileName, contentType, kind, size }: OpenableFile) => ({ file: JSON.stringify({ id, fileName, contentType, kind, size }) });

/** Phase 95: meeting notes have a screen of their own. */
export const openNotes = (file: OpenableFile) => router.push({ pathname: '/notes', params: paramsOf(file) });

/** Under a voice note, a long recording or a video: its text, or the way to it. */
export function VoiceText({ file, mine, transcription }: { file: MessageAttachmentResponse; mine: boolean; transcription: Transcription | undefined }) {
  const palette = usePalette();
  const small = { color: palette.muted, fontSize: 12 };
  const { job = null, error } = transcription?.transcriber.find(file.id) ?? {};
  const link = (title: string, onPress: () => void) => (
    <Pressable accessibilityRole="button" hitSlop={8} onPress={onPress}>
      <Text style={{ color: palette.primary, fontSize: 13, fontWeight: '600' }}>{title}</Text>
    </Pressable>
  );
  // Phase 93: a text with times has a screen of its own. Phase 94: texts are corrected and approved there.
  const open = () => router.push({ pathname: '/transcript', params: paramsOf(file) });
  if (file.hasTranscript || job?.lines) {
    return (
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 16, rowGap: 8 }}>
        {link(transcriptText('show'), open)}
        {file.hasNotes && link(notesText('show'), () => openNotes(file))}
      </View>
    );
  }
  const text = file.transcript ?? (job?.state === 'done' ? job.text : null);
  if (text != null) {
    return (
      <View style={text ? { borderStartWidth: 2, borderColor: palette.primary, paddingStart: 8, gap: 4 } : { gap: 4 }}>
        <Text style={small}>{text ? transcriptLabel(file.transcriptStatus) : transcriptText('nothing')}</Text>
        {!!text && (
          <Text style={{ color: palette.text, fontSize: 16 }} selectable>
            {text}
          </Text>
        )}
        {typeof file.transcriptRevision === 'number' && (mine || transcription?.transcriber.state?.canCorrect) && link(transcriptText('correct'), open)}
      </View>
    );
  }
  if (!transcription) return null;
  const { transcriber, ask } = transcription;
  if (job?.state === 'waiting' || job?.state === 'running') {
    return (
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 12 }}>
        <Text style={small}>
          {job.state === 'running' ? transcriptText('running') : job.nextAttemptAt ? transcriptText('again', { time: formatTime(job.nextAttemptAt) }) : transcriptText('waiting')}
          {job.progress ? ` ${transcriptText('progress', { percent: String(job.progress) })}` : ''}
        </Text>
        {job.canCancel && link(transcriptText('cancel'), () => void transcriber.cancel(file.id))}
      </View>
    );
  }
  const problem = error !== undefined ? errorText(error) : job?.error ? errorText(new ApiError('http', { status: 409, code: job.error })) : null;
  return (
    <>
      {problem !== null && (
        <Text accessibilityRole="alert" style={{ color: palette.danger, fontSize: 12 }}>
          {transcriptText('failed')} {problem}
        </Text>
      )}
      {(file.kind === 'video' ? transcriber.recordings : transcriber.available) && link(transcriptText(job?.state === 'failed' ? 'retry' : 'action'), () => ask(file.id))}
    </>
  );
}
