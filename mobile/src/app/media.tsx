import { router, Stack, useLocalSearchParams } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useVideoPlayer, VideoView } from 'expo-video';
import { useEffect, useMemo, useState, type ComponentProps } from 'react';
import { ActivityIndicator, FlatList, Pressable, Text, useWindowDimensions, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ApiClient } from '@/api/client';
import { ruentis } from '@/api/ruentis';
import { playback } from '@/chat/player';
import { ZoomablePicture } from '@/chat/ZoomablePicture';
import { downloadFile, formatSize, openAttachment, type OpenableFile } from '@/files';
import { errorText, t } from '@/i18n';
import { useSession } from '@/session';

/** Phase 139: the pictures of a message, or a video, on the whole screen. */
export default function MediaScreen() {
  const params = useLocalSearchParams<{ files: string; index?: string; at?: string }>();
  const files = useMemo(() => JSON.parse(params.files) as OpenableFile[], [params.files]);
  const { api, realtime } = useSession();
  const insets = useSafeAreaInsets();
  const screen = useWindowDimensions();
  const size = useMemo(() => ({ width: screen.width, height: screen.height }), [screen.width, screen.height]);
  const first = Math.min(files.length - 1, Math.max(0, Number(params.index ?? 0) || 0));
  const [index, setIndex] = useState(first);
  const [zoomed, setZoomed] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [opening, setOpening] = useState(false);
  const file = files[index]!;
  const video = file.kind === 'video';

  useEffect(() => playback.pause(), []);

  // Phase 144: a private chat that ends takes its open picture away.
  const chatId = file.privateChat;
  useEffect(() => (chatId ? realtime?.onPrivateChat((event) => event.chatId === chatId && event.status === 'ended' && router.back()) : undefined), [chatId, realtime]);

  const openElsewhere = async () => {
    if (!api || opening) return;
    setOpening(true);
    try {
      await openAttachment(api, file, t.openWith);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setOpening(false);
    }
  };
  const button = { minWidth: 48, height: 48, paddingHorizontal: 12, alignItems: 'center' as const, justifyContent: 'center' as const };
  const white = { color: '#ffffff', fontSize: 16 };

  return (
    <View style={{ flex: 1, backgroundColor: '#000000' }}>
      <Stack.Screen options={{ headerShown: false, presentation: 'fullScreenModal', contentStyle: { backgroundColor: '#000000' } }} />
      <StatusBar style="light" />
      {!api ? null : video ? (
        <Video api={api} file={file} at={Number(params.at) || 0} top={insets.top + 48} bottom={insets.bottom + 16} onError={setError} />
      ) : (
        <FlatList
          // Starts again in another size, so that the picture stays in its place.
          key={size.width}
          horizontal
          pagingEnabled
          scrollEnabled={!zoomed && files.length > 1}
          showsHorizontalScrollIndicator={false}
          data={files}
          keyExtractor={(f) => f.id}
          initialScrollIndex={index}
          getItemLayout={(_, i) => ({ length: size.width, offset: size.width * i, index: i })}
          windowSize={3}
          initialNumToRender={1}
          onMomentumScrollEnd={(event) => {
            const now = Math.round(event.nativeEvent.contentOffset.x / size.width);
            if (now !== index && files[now]) {
              setIndex(now);
              setError(null);
            }
          }}
          renderItem={({ item, index: i }) => (
            <Picture
              api={api}
              file={item}
              name={item.fileName}
              screen={size}
              active={i === index}
              onZoomed={setZoomed}
              onFailed={() => i === index && setError(t.cannotShow)}
            />
          )}
        />
      )}
      <View style={{ position: 'absolute', top: 0, left: 0, right: 0, paddingTop: insets.top, flexDirection: 'row', alignItems: 'center', backgroundColor: 'rgba(0,0,0,0.5)' }}>
        <Pressable accessibilityRole="button" accessibilityLabel={t.close} onPress={() => router.back()} style={button}>
          <Text style={{ ...white, fontSize: 20 }}>✕</Text>
        </Pressable>
        <Text numberOfLines={1} style={{ ...white, flex: 1 }}>
          {file.fileName}
        </Text>
        {files.length > 1 && (
          <Text accessibilityLabel={t.pictureOf(index + 1, files.length)} style={white}>
            {index + 1} / {files.length}
          </Text>
        )}
        <Pressable accessibilityRole="button" accessibilityState={{ busy: opening }} disabled={opening} onPress={() => void openElsewhere()} style={button}>
          {opening ? <ActivityIndicator color="#ffffff" /> : <Text style={{ ...white, fontWeight: '600' }}>{t.share}</Text>}
        </Pressable>
      </View>
      {error && (
        <View style={{ position: 'absolute', left: 16, right: 16, bottom: insets.bottom + 24, padding: 12, borderRadius: 8, backgroundColor: 'rgba(0,0,0,0.75)' }}>
          <Text accessibilityRole="alert" style={{ ...white, textAlign: 'center' }}>
            {error}
          </Text>
        </View>
      )}
    </View>
  );
}

/** Pictures of a private chat come from the app's own copy, so that the phone keeps none. */
function Picture({ api, file, ...shown }: { api: ApiClient; file: OpenableFile } & Omit<ComponentProps<typeof ZoomablePicture>, 'uri'>) {
  const [uri, setUri] = useState(() => (file.privateChat ? null : api.url(ruentis.contentPath(file.id))));
  const { onFailed } = shown;
  useEffect(() => {
    if (uri) return;
    let current = true;
    downloadFile(api, file).then(
      (local) => current && setUri(local),
      () => current && onFailed(),
    );
    return () => {
      current = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, file.id]);
  return uri ? <ZoomablePicture uri={uri} {...shown} /> : <View style={shown.screen} />;
}

/** Brings the video to the phone, then plays it: the phone's player cannot use the app's sign-in. */
function Video({ api, file, at, top, bottom, onError }: { api: ApiClient; file: OpenableFile; at: number; top: number; bottom: number; onError: (message: string) => void }) {
  const [uri, setUri] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let current = true;
    downloadFile(api, file).then(
      (local) => current && setUri(local),
      (err: unknown) => {
        if (!current) return;
        setFailed(true);
        onError(errorText(err));
      },
    );
    return () => {
      current = false;
    };
  }, [api, file, onError]);

  if (failed) return null;
  if (uri) return <VideoFile uri={uri} at={at} name={file.fileName} top={top} bottom={bottom} onUnplayable={() => onError(t.cannotPlayVideo)} />;
  return (
    <View accessible accessibilityLabel={t.loading} style={{ flex: 1, alignItems: 'center', justifyContent: 'center', gap: 12 }}>
      <ActivityIndicator color="#ffffff" size="large" />
      <Text style={{ color: '#ffffff' }}>
        {t.loading} {formatSize(file.size)}
      </Text>
    </View>
  );
}

function VideoFile({ uri, at, name, top, bottom, onUnplayable }: { uri: string; at: number; name: string; top: number; bottom: number; onUnplayable: () => void }) {
  const player = useVideoPlayer({ uri }, (p) => {
    if (at > 0) p.currentTime = at;
    p.play();
  });
  const [unplayable, setUnplayable] = useState(false);
  useEffect(() => {
    const failed = () => {
      setUnplayable(true);
      onUnplayable();
    };
    if (player.status === 'error') failed();
    const subscription = player.addListener('statusChange', ({ status }) => status === 'error' && failed());
    return () => subscription.remove();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [player]);
  if (unplayable) return null;
  return <VideoView player={player} accessibilityLabel={name} nativeControls contentFit="contain" allowsPictureInPicture={false} style={{ flex: 1, marginTop: top, marginBottom: bottom }} />;
}
