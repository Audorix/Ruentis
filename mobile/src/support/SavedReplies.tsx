import { useEffect, useState } from 'react';
import { FlatList, Modal, Pressable, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { SavedReplyResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { ErrorText, LinkButton } from '@/components';
import { errorText, fill, support, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** The organization's saved replies: a tap puts one into the reply, to be read before it is sent. They are managed on the web. */
export function SavedReplies({ organizationId, visible, onPick, onClose }: { organizationId: string; visible: boolean; onPick: (body: string) => void; onClose: () => void }) {
  const { api } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [replies, setReplies] = useState<SavedReplyResponse[] | null>(null);
  const [search, setSearch] = useState('');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!visible || !api) return;
    let current = true;
    setSearch('');
    setError(null);
    knockTwice.savedReplies(api, organizationId).then(
      (list) => current && setReplies(list),
      (err) => current && setError(errorText(err)),
    );
    return () => {
      current = false;
    };
  }, [visible, api, organizationId]);

  const text = search.trim().toLowerCase();
  const shown = (replies ?? []).filter((r) => !text || r.title.toLowerCase().includes(text) || r.body.toLowerCase().includes(text));
  return (
    <Modal visible={visible} animationType="slide" onRequestClose={onClose}>
      <View style={{ flex: 1, paddingTop: insets.top, backgroundColor: palette.bg }}>
        <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingHorizontal: 16, paddingVertical: 8 }}>
          <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 18, fontWeight: '700' }}>
            {support.savedReplies.title}
          </Text>
          <LinkButton title={t.close} onPress={onClose} />
        </View>
        <TextInput
          accessibilityLabel={support.savedReplies.search}
          placeholder={support.savedReplies.search}
          placeholderTextColor={palette.muted}
          value={search}
          onChangeText={setSearch}
          autoCorrect={false}
          style={{ marginHorizontal: 16, borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
        />
        {error && (
          <View style={{ padding: 16 }}>
            <ErrorText>{error}</ErrorText>
          </View>
        )}
        <FlatList
          data={shown}
          keyExtractor={(r) => r.id}
          keyboardShouldPersistTaps="handled"
          contentContainerStyle={{ paddingVertical: 8, paddingBottom: insets.bottom + 8 }}
          ListEmptyComponent={<Text style={{ color: palette.muted, padding: 16 }}>{replies === null ? (error ? '' : t.loading) : replies.length === 0 ? t.supportNoSavedReplies : support.savedReplies.noMatch}</Text>}
          renderItem={({ item }) => (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={fill(support.savedReplies.insert, { title: item.title })}
              accessibilityHint={item.body}
              onPress={() => onPick(item.body)}
              style={({ pressed }) => ({ paddingHorizontal: 16, paddingVertical: 12, gap: 2, borderBottomWidth: 1, borderBottomColor: palette.border, backgroundColor: pressed ? palette.surface : palette.bg })}
            >
              <Text style={{ color: palette.text, fontSize: 16, fontWeight: '600' }}>{item.title}</Text>
              <Text numberOfLines={3} style={{ color: palette.muted }}>
                {item.body}
              </Text>
            </Pressable>
          )}
        />
      </View>
    </Modal>
  );
}
