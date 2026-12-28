import { useCallback, useMemo, useState, useSyncExternalStore } from 'react';
import { Image, Text, View } from 'react-native';
import { SvgXml } from 'react-native-svg';
import type { ConversationSummaryResponse, UserSummary } from '@contracts';
import { conversationFace, drawnFace } from './faces';
import { useSession } from './session';
import { usePalette } from './theme';

const nobody: ReadonlySet<string> = new Set();

/** Phase 140: who is online, of the people this account may see; nobody while there is no connection. */
export function useOnline(): ReadonlySet<string> {
  const { realtime } = useSession();
  const subscribe = useCallback((changed: () => void) => realtime?.onPresence(changed) ?? (() => undefined), [realtime]);
  return useSyncExternalStore(subscribe, () => realtime?.online ?? nobody);
}

/**
 * A person's photo, the picture they made on the web, or their initials. Decoration beside their
 * name: what the green dot says belongs in the text for screen readers.
 */
export function Face({ user, size = 36, online = false }: { user: Pick<UserSummary, 'id' | 'avatar'>; size?: number; online?: boolean }) {
  const palette = usePalette();
  const { api } = useSession();
  const [failed, setFailed] = useState<string | null>(null);
  const { initials, photoUrl, generatedStyle, generatedSeed } = user.avatar;
  const photo = api && photoUrl && photoUrl !== failed ? photoUrl : null;
  const drawing = useMemo(() => (!photo && generatedStyle && generatedSeed ? drawnFace(generatedStyle, generatedSeed) : null), [photo, generatedStyle, generatedSeed]);
  const dot = Math.max(10, Math.round(size * 0.3));
  return (
    <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={{ width: size, height: size }}>
      <View style={{ width: size, height: size, borderRadius: size / 2, overflow: 'hidden', alignItems: 'center', justifyContent: 'center', backgroundColor: palette.mine }}>
        {photo ? (
          <Image source={{ uri: api!.url(photo) }} resizeMethod="resize" onError={() => setFailed(photo)} style={{ width: size, height: size }} />
        ) : drawing ? (
          <SvgXml xml={drawing} width={size} height={size} />
        ) : (
          <Text allowFontScaling={false} style={{ color: palette.text, fontWeight: '700', fontSize: Math.round(size * 0.38) }}>
            {initials || '?'}
          </Text>
        )}
      </View>
      {online && (
        <View style={{ position: 'absolute', right: -1, bottom: -1, width: dot, height: dot, borderRadius: dot / 2, borderWidth: 2, borderColor: palette.bg, backgroundColor: palette.online }} />
      )}
    </View>
  );
}

/** The other person of a direct chat, or the first letters of a group. */
export function ConversationFace({ conversation, size, online }: { conversation: ConversationSummaryResponse; size?: number; online?: boolean }) {
  return <Face user={conversationFace(conversation)} {...(size ? { size } : {})} online={!!online} />;
}
