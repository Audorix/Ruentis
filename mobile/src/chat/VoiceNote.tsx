import { useAudioRecorder, requestRecordingPermissionsAsync, setAudioModeAsync, RecordingPresets, type RecordingOptions } from 'expo-audio';
import { File } from 'expo-file-system';
import { useKeepAwake } from 'expo-keep-awake';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, Text, View } from 'react-native';
import type { AttachmentLimitsResponse } from '@contracts';
import type { LocalFile } from '@/api/knockTwice';
import { ErrorText, SmallButton } from '@/components';
import { formatSize } from '@/files';
import { errorText, mediaText, t } from '@/i18n';
import { formatDuration, stampedName } from '@/mediaRules';
import { usePalette } from '@/theme';
import { AudioPlayer } from './AudioPlayer';
import { allowed } from './permissions';
import { playback } from './player';

/** As in the web app (Phase 69): recording stops on its own here. */
export const maxVoiceNoteSeconds = 5 * 60;
const extension = 'm4a';
const previewId = 'voice-note';

/** Speech in AAC, which every browser and phone plays: about half a megabyte a minute. */
const options: RecordingOptions = { ...RecordingPresets.HIGH_QUALITY!, numberOfChannels: 1, bitRate: 64000 };

/** The recording was uploaded, but the file check did not clear it. */
export class VoiceNoteNotReady extends Error {}

type State =
  | { step: 'starting' }
  | { step: 'recording'; seconds: number }
  | { step: 'preview' | 'sending'; uri: string; seconds: number; atLimit: boolean };

/**
 * Phase 139: records a voice note in the place of the message field, starting at once. Stop shows a
 * player to listen first; nothing leaves the phone until Send.
 */
export function VoiceNotePanel({ limits, onSend, onClose }: {
  limits: () => Promise<AttachmentLimitsResponse>;
  /** Uploads and sends it, unless it was discarded meanwhile; a failure keeps the recording. */
  onSend: (file: LocalFile, discarded: () => boolean) => Promise<void>;
  onClose: (error?: string) => void;
}) {
  useKeepAwake();
  const palette = usePalette();
  const [state, setState] = useState<State>({ step: 'starting' });
  const [error, setError] = useState<string | null>(null);
  const stopping = useRef(false);
  /** Set while there is a file on the phone that belongs to nobody else. */
  const file = useRef<string | null>(null);
  /** Where the recorder writes: it cannot be asked any more once the panel is closed. */
  const writing = useRef<string | null>(null);
  const sending = useRef(false);
  const closed = useRef(false);
  /** Discarded while it was being sent. Leaving the chat does not stop it. */
  const givenUp = useRef(false);
  const close = useRef(onClose);
  close.current = onClose;

  const stop = useRef<(atLimit?: boolean) => void>(() => undefined);
  // The phone stopped it, for a call for example: what there is can still be sent.
  const recorder = useAudioRecorder(options, (status) => {
    if (status.isFinished || status.hasError) stop.current();
  });

  const discard = useCallback(() => {
    playback.stop(previewId);
    erase(file.current);
    file.current = null;
  }, []);

  const start = useCallback(async () => {
    setError(null);
    setState({ step: 'starting' });
    playback.stop();
    if (!(await allowed(requestRecordingPermissionsAsync, t.microphoneDenied))) {
      if (!closed.current) close.current();
      return;
    }
    try {
      await setAudioModeAsync({ allowsRecording: true, playsInSilentMode: true, interruptionMode: 'doNotMix' });
      await recorder.prepareToRecordAsync();
      if (closed.current) return;
      stopping.current = false;
      recorder.record();
      writing.current = recorder.uri;
      setState({ step: 'recording', seconds: 0 });
    } catch {
      void endRecording();
      if (!closed.current) close.current(t.microphoneUnavailable);
    }
  }, [recorder]);

  stop.current = (atLimit = false) => {
    if (stopping.current || state.step !== 'recording') return;
    stopping.current = true;
    const seconds = Math.min(maxVoiceNoteSeconds, state.seconds);
    void (async () => {
      try {
        await recorder.stop();
      } catch {
        // Stopped by the phone already.
      }
      await endRecording();
      if (closed.current) {
        erase(writing.current);
        return;
      }
      const uri = recorder.uri ?? writing.current;
      if (!uri || !(new File(uri).size > 0)) {
        close.current(t.nothingRecorded);
        return;
      }
      file.current = uri;
      setState({ step: 'preview', uri, seconds, atLimit });
    })();
  };

  useEffect(() => {
    void start();
    // Says so at once where the installation does not take these files, not after recording.
    limits().then(
      ({ allowedExtensions }) => {
        if (!closed.current && !allowedExtensions.includes(extension)) close.current(t.voiceNotAllowed);
      },
      () => undefined, // without a connection it can still be recorded
    );
    const subscription = AppState.addEventListener('change', (next) => {
      if (next === 'background') stop.current();
    });
    return () => {
      closed.current = true;
      subscription.remove();
      if (stopping.current || file.current) {
        if (!sending.current) discard();
      } else {
        // The hook closes the recorder itself; what it wrote is not kept.
        void endRecording().then(() => erase(writing.current));
      }
    };
    // Once, on opening.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const recording = state.step === 'recording';
  useEffect(() => {
    if (!recording) return;
    const timer = setInterval(() => {
      const seconds = recorder.getStatus().durationMillis / 1000;
      setState((s) => (s.step === 'recording' ? { step: 'recording', seconds } : s));
      if (seconds >= maxVoiceNoteSeconds) stop.current(true);
    }, 250);
    return () => clearInterval(timer);
  }, [recording, recorder]);

  const send = async () => {
    if (state.step !== 'preview') return;
    const { uri } = state;
    setError(null);
    playback.stop(previewId);
    sending.current = true;
    setState({ ...state, step: 'sending' });
    try {
      const blob = new File(uri);
      const { maxFileSize } = await limits();
      if (blob.size > maxFileSize) {
        setError(t.tooLarge(formatSize(maxFileSize)));
        setState({ ...state, step: 'preview' });
        return;
      }
      await onSend({ uri, blob, name: stampedName('voice-note', extension), type: 'audio/mp4', size: blob.size }, () => givenUp.current);
      discard();
      if (!closed.current) close.current();
    } catch (err) {
      if (closed.current) {
        discard();
        return;
      }
      setError(err instanceof VoiceNoteNotReady ? mediaText('notReady') : errorText(err));
      setState({ ...state, step: 'preview' });
    } finally {
      sending.current = false;
    }
  };

  const row = { flexDirection: 'row' as const, flexWrap: 'wrap' as const, alignItems: 'center' as const, gap: 8 };
  return (
    <View accessibilityLabel={mediaText('label')} style={{ padding: 8, gap: 8, borderTopWidth: 1, borderTopColor: palette.border, marginTop: 8 }}>
      {state.step === 'starting' ? (
        <ActivityIndicator color={palette.primary} style={{ height: 44 }} />
      ) : state.step === 'recording' ? (
        <View style={row}>
          <View style={{ width: 12, height: 12, borderRadius: 6, backgroundColor: palette.danger }} />
          <View style={{ flex: 1 }}>
            <Text style={{ color: palette.text, fontWeight: '600' }}>
              {mediaText('recording')} {formatDuration(state.seconds)}
            </Text>
            <Text style={{ color: palette.muted, fontSize: 12 }}>{mediaText('limit', { time: formatDuration(maxVoiceNoteSeconds) })}</Text>
          </View>
          <SmallButton title={mediaText('cancel')} label={mediaText('cancel')} onPress={() => onClose()} />
          <SmallButton title={mediaText('stop')} label={mediaText('stop')} primary onPress={() => stop.current()} />
        </View>
      ) : (
        <>
          <View style={row}>
            <AudioPlayer id={previewId} name={mediaText('preview')} size={formatDuration(state.seconds)} load={async () => state.uri} onError={() => setError(t.microphoneUnavailable)} />
            {state.atLimit && <Text style={{ color: palette.muted, fontSize: 12 }}>{mediaText('stoppedAtLimit')}</Text>}
          </View>
          <View style={{ ...row, justifyContent: 'flex-end' }}>
            <SmallButton
              title={mediaText('discard')}
              label={mediaText('discard')}
              onPress={() => {
                givenUp.current = true;
                onClose();
              }}
            />
            <SmallButton
              title={mediaText('again')}
              label={mediaText('again')}
              disabled={state.step === 'sending'}
              onPress={() => {
                discard();
                void start();
              }}
            />
            <SmallButton title={state.step === 'sending' ? mediaText('sending') : t.send} label={mediaText('send')} primary disabled={state.step === 'sending'} onPress={() => void send()} />
          </View>
        </>
      )}
      {error && <ErrorText>{error}</ErrorText>}
    </View>
  );
}

/** Lets sound come out of the loudspeaker again; an iPhone uses the earpiece while recording. */
const endRecording = () => setAudioModeAsync({ allowsRecording: false, playsInSilentMode: true }).catch(() => undefined);

function erase(uri: string | null): void {
  if (!uri) return;
  try {
    const file = new File(uri);
    if (file.exists) file.delete();
  } catch {
    // The system clears the cache later; signing out does too.
  }
}
