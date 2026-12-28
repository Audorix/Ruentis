import { useState } from 'react';
import { ActivityIndicator, Pressable, Text, View, type AccessibilityActionEvent, type GestureResponderEvent } from 'react-native';
import { t } from '@/i18n';
import { formatDuration } from '@/mediaRules';
import { usePalette } from '@/theme';
import { playback, usePlaying, useSpeed } from './player';

/**
 * Phase 139: plays a voice note or another sound file in the chat: play and pause, going to another
 * place, and the speed. `load` brings the file to the phone the first time.
 */
export function AudioPlayer({ id, name, size, load, onOpen, onError, onLongPress }: {
  id: string;
  name: string;
  /** Shown until the length is known. */
  size?: string;
  load: () => Promise<string>;
  /** Hands the file to another app; absent for a recording not sent yet. */
  onOpen?: () => void;
  onError: (error: unknown) => void;
  onLongPress?: () => void;
}) {
  const palette = usePalette();
  const playing = usePlaying(id);
  const speed = useSpeed();
  const [width, setWidth] = useState(0);
  const small = { color: palette.muted, fontSize: 12 };
  const state = playing?.state;
  const duration = playing?.duration ?? 0;
  const position = playing?.position ?? 0;
  const seek = (event: GestureResponderEvent) => {
    if (width > 0) playback.seek(id, (event.nativeEvent.locationX / width) * duration);
  };
  const step = (event: AccessibilityActionEvent) => playback.seek(id, position + (event.nativeEvent.actionName === 'increment' ? 5 : -5));

  return (
    <View style={{ width: 240, maxWidth: '100%', padding: 8, gap: 2, borderRadius: 8, backgroundColor: palette.bg, borderWidth: 1, borderColor: palette.border }}>
      <Pressable
        accessibilityRole={onOpen ? 'button' : undefined}
        accessibilityLabel={onOpen ? t.openFile(name) : undefined}
        disabled={!onOpen}
        hitSlop={6}
        onPress={onOpen}
        onLongPress={onLongPress}
        delayLongPress={350}
      >
        <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600', fontSize: 13 }}>
          {name}
        </Text>
      </Pressable>
      {state === 'unplayable' ? (
        <Text accessibilityLiveRegion="polite" style={small}>
          {onOpen ? t.cannotPlayAudio : t.nothingRecorded}
        </Text>
      ) : (
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10 }}>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={state === 'playing' ? t.pauseNamed(name) : t.playNamed(name)}
            accessibilityState={{ busy: state === 'loading' }}
            disabled={state === 'loading'}
            hitSlop={4}
            onPress={() => void playback.toggle(id, load).catch(onError)}
            style={{ width: 40, height: 40, borderRadius: 20, alignItems: 'center', justifyContent: 'center', backgroundColor: palette.primary }}
          >
            {state === 'loading' ? <ActivityIndicator color={palette.onPrimary} /> : <PlayGlyph pause={state === 'playing'} color={palette.onPrimary} />}
          </Pressable>
          <View style={{ flex: 1 }}>
            <View
              accessible
              accessibilityRole="adjustable"
              accessibilityLabel={t.playPosition}
              accessibilityValue={{ text: `${formatDuration(position)} / ${formatDuration(duration)}` }}
              accessibilityActions={[{ name: 'increment' }, { name: 'decrement' }]}
              onAccessibilityAction={step}
              onLayout={(event) => setWidth(event.nativeEvent.layout.width)}
              // Only while it is open: otherwise a finger here scrolls the chat.
              onStartShouldSetResponder={() => duration > 0}
              onResponderTerminationRequest={() => false}
              onResponderGrant={seek}
              onResponderMove={seek}
              style={{ height: 28, justifyContent: 'center' }}
            >
              <View pointerEvents="none" style={{ height: 4, borderRadius: 2, backgroundColor: palette.border, overflow: 'hidden' }}>
                <View style={{ height: 4, width: `${duration > 0 ? Math.min(100, (position / duration) * 100) : 0}%`, backgroundColor: palette.primary }} />
              </View>
            </View>
            <Text style={small}>{duration > 0 ? `${formatDuration(position)} / ${formatDuration(duration)}` : (size ?? '')}</Text>
          </View>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={t.playSpeed(speed)}
            hitSlop={8}
            onPress={() => playback.changeSpeed()}
            style={{ minWidth: 36, paddingVertical: 6, alignItems: 'center' }}
          >
            <Text style={{ color: palette.primary, fontWeight: '700', fontSize: 13 }}>{speed.toLocaleString()}×</Text>
          </Pressable>
        </View>
      )}
    </View>
  );
}

/** Drawn, because phones show the characters for it as coloured pictures. */
export function PlayGlyph({ pause, color, size = 14 }: { pause?: boolean; color: string; size?: number }) {
  if (pause) {
    const bar = { width: size * 0.32, height: size, backgroundColor: color, borderRadius: 1 };
    return (
      <View style={{ flexDirection: 'row', gap: size * 0.28 }}>
        <View style={bar} />
        <View style={bar} />
      </View>
    );
  }
  return (
    <View
      style={{ width: 0, height: 0, marginLeft: size * 0.2, borderTopWidth: size / 2, borderBottomWidth: size / 2, borderLeftWidth: size * 0.85, borderTopColor: 'transparent', borderBottomColor: 'transparent', borderLeftColor: color }}
    />
  );
}
