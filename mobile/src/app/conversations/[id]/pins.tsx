import { Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { Pressable, RefreshControl, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { ConversationSummaryResponse, PinnedFileResponse, PinnedMessageResponse } from '@contracts';
import { toPlainText } from '@shared/messageFormat';
import { ruentis } from '@/api/ruentis';
import { isHidden } from '@/blocking';
import { canPinIn } from '@/chat/rules';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { showFile } from '@/chat/showFile';
import { formatSize } from '@/files';
import { errorText, formatTime, hiddenText, namedWithBot, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** What is pinned in a conversation for everyone: messages and files. */
export default function PinsScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const { api, blocked, brandingRemoved } = useSession();
  const palette = usePalette();
  const [messages, setMessages] = useState<PinnedMessageResponse[] | null>(null);
  const [files, setFiles] = useState<PinnedFileResponse[]>([]);
  const [canPin, setCanPin] = useState(false);
  const [type, setType] = useState<ConversationSummaryResponse['type'] | undefined>();
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const [pins, filePins, detail] = await Promise.all([ruentis.pins(api, id), ruentis.filePins(api, id), ruentis.detail(api, id)]);
      setMessages(pins);
      setFiles(filePins);
      setCanPin(canPinIn(detail.conversation));
      setType(detail.conversation.type);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api, id]);

  useEffect(() => {
    void load();
  }, [load]);

  const refresh = async () => {
    setRefreshing(true);
    await load();
    setRefreshing(false);
  };

  const run = (call: Promise<unknown>) => call.then(load, (err: unknown) => setError(errorText(err)));
  const empty = messages !== null && messages.length === 0 && files.length === 0;
  const heading = { color: palette.muted, fontWeight: '700' as const, marginTop: 8 };
  const card = { padding: 12, borderRadius: 10, backgroundColor: palette.surface, gap: 4 };

  return (
    <SafeAreaView edges={['bottom']} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.pins }} />
      <ScrollView contentContainerStyle={{ padding: 12, gap: 8 }} refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => void refresh()} />}>
        {error && <ErrorText>{error}</ErrorText>}
        {messages === null && !error && <Text style={{ color: palette.muted }}>{t.loading}</Text>}
        {empty && <Text style={{ color: palette.muted }}>{t.noPins}</Text>}
        {!!messages?.length && <Text style={heading}>{t.pinnedMessages}</Text>}
        {messages?.map((pin) => (
          <View key={pin.entry.id} style={card}>
            <Text style={{ color: palette.primary, fontWeight: '700' }}>{namedWithBot(pin.entry.actor?.displayName ?? t.someone, pin.entry.actor)}</Text>
            <Text style={{ color: palette.text }} selectable>
              {pin.entry.deletedAtUtc ? t.deleted : isHidden(blocked, type, pin.entry.actor) ? hiddenText.hidden : toPlainText(pin.entry.body) || t.fileOnly}
            </Text>
            <Text style={{ color: palette.muted, fontSize: 12 }}>
              {formatTime(pin.entry.createdAtUtc)}
              {pin.pinnedBy ? ` · ${t.pinnedBy(pin.pinnedBy.displayName)}` : ''}
            </Text>
            {canPin && <LinkButton title={t.unpin} onPress={() => api && void run(ruentis.setPinned(api, id, pin.entry.id, false))} />}
          </View>
        ))}
        {files.length > 0 && <Text style={heading}>{t.pinnedFiles}</Text>}
        {files.map((pin) => {
          const file = pin.file.file;
          return (
            <View key={file.id} style={card}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={t.openFile(file.fileName)}
                onPress={() => api && showFile(api, file).catch((err: unknown) => setError(errorText(err)))}
              >
                <Text style={{ color: palette.text, fontWeight: '600' }}>📄 {file.fileName}</Text>
                <Text style={{ color: palette.muted, fontSize: 12 }}>
                  {formatSize(file.size)}
                  {pin.pinnedBy ? ` · ${t.pinnedBy(pin.pinnedBy.displayName)}` : ''}
                </Text>
              </Pressable>
              {canPin && <LinkButton title={t.unpinFile(file.fileName)} onPress={() => api && void run(ruentis.setFilePinned(api, id, file.id, false))} />}
            </View>
          );
        })}
      </ScrollView>
      <CopyrightNotice hidden={brandingRemoved} />
    </SafeAreaView>
  );
}
