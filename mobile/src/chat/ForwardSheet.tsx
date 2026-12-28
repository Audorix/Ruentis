import { useEffect, useMemo, useState } from 'react';
import { FlatList, KeyboardAvoidingView, Modal, Platform, Pressable, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse, ConversationSummaryResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { ErrorText, LinkButton, PrimaryButton } from '@/components';
import { ConversationFace } from '@/Face';
import { errorText, t, toolText } from '@/i18n';
import { useSession } from '@/session';
import { layout, usePalette } from '@/theme';
import { newClientMessageId } from '@/timeline';
import { forwardTargets } from './rules';
import { useAfterSheet } from './useAfterSheet';

/** Picks a conversation and an optional comment, then sends a copy of the message there (Phase 132). */
export function ForwardSheet({
  conversationId,
  entry,
  onDone,
  onClose,
}: {
  conversationId: string;
  entry: ConversationEntryResponse | null;
  onDone: () => void;
  onClose: () => void;
}) {
  const visible = useAfterSheet(entry);
  return (
    <Modal visible={visible && !!entry} transparent animationType="slide" onRequestClose={onClose}>
      {entry && <Sheet key={entry.id} conversationId={conversationId} entry={entry} onDone={onDone} onClose={onClose} />}
    </Modal>
  );
}

function Sheet({ conversationId, entry, onDone, onClose }: { conversationId: string; entry: ConversationEntryResponse; onDone: () => void; onClose: () => void }) {
  const { api } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [conversations, setConversations] = useState<ConversationSummaryResponse[] | null>(null);
  const [filter, setFilter] = useState('');
  const [target, setTarget] = useState<string | null>(null);
  const [comment, setComment] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // One key per sheet: trying again after a lost connection never forwards twice.
  const [clientMessageId] = useState(() => newClientMessageId());

  useEffect(() => {
    if (api) knockTwice.conversations(api).then(setConversations, (err: unknown) => setError(errorText(err)));
  }, [api]);

  const shown = useMemo(() => forwardTargets(conversations ?? [], filter), [conversations, filter]);
  // What is sent is always visible: a choice the filter hides does not count.
  const chosen = shown.some((c) => c.id === target) ? target : null;

  const send = async () => {
    if (!api || !chosen || busy) return;
    setBusy(true);
    setError(null);
    try {
      await knockTwice.forward(api, conversationId, entry.id, { targetConversationId: chosen, clientMessageId, ...(comment.trim() ? { comment: comment.trim() } : {}) });
      onDone();
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
    }
  };

  const field = { borderWidth: 1, borderColor: palette.border, borderRadius: 10, padding: 10, color: palette.text, backgroundColor: palette.surface };
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1, justifyContent: 'flex-end', backgroundColor: 'rgba(0,0,0,0.35)' }}>
      <Pressable accessibilityRole="button" accessibilityLabel={t.close} onPress={onClose} style={{ height: insets.top + 40 }} />
      <View accessibilityViewIsModal style={{ flex: 1, padding: 16, paddingBottom: insets.bottom + 8, gap: 12, backgroundColor: palette.bg, borderTopLeftRadius: 16, borderTopRightRadius: 16, ...layout.sheet }}>
        <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 18, fontWeight: '700' }}>
          {toolText('forwardTitle')}
        </Text>
        <TextInput
          accessibilityLabel={toolText('forwardFilter')}
          placeholder={toolText('forwardFilter')}
          placeholderTextColor={palette.muted}
          autoCorrect={false}
          value={filter}
          onChangeText={setFilter}
          style={field}
        />
        {error && <ErrorText>{error}</ErrorText>}
        <FlatList
          accessibilityRole="radiogroup"
          accessibilityLabel={toolText('forwardTo')}
          style={{ flex: 1 }}
          keyboardShouldPersistTaps="handled"
          data={shown}
          keyExtractor={(c) => c.id}
          ListEmptyComponent={conversations || error ? undefined : <Text style={{ color: palette.muted }}>{t.loading}</Text>}
          renderItem={({ item }) => {
            const checked = item.id === target;
            return (
              <Pressable
                accessibilityRole="radio"
                accessibilityState={{ checked }}
                onPress={() => setTarget(item.id)}
                style={{ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 48 }}
              >
                <View style={{ width: 22, height: 22, borderRadius: 11, borderWidth: 2, borderColor: checked ? palette.primary : palette.muted, alignItems: 'center', justifyContent: 'center' }}>
                  {checked && <View style={{ width: 10, height: 10, borderRadius: 5, backgroundColor: palette.primary }} />}
                </View>
                <ConversationFace conversation={item} />
                <View style={{ flex: 1 }}>
                  <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16 }}>
                    {item.title}
                  </Text>
                  {!!item.organizationName && (
                    <Text numberOfLines={1} style={{ color: palette.muted, fontSize: 12 }}>
                      {item.organizationName}
                    </Text>
                  )}
                </View>
              </Pressable>
            );
          }}
        />
        <TextInput
          accessibilityLabel={toolText('forwardComment')}
          placeholder={toolText('forwardComment')}
          placeholderTextColor={palette.muted}
          multiline
          maxLength={4000}
          value={comment}
          onChangeText={setComment}
          style={[field, { maxHeight: 90 }]}
        />
        <PrimaryButton title={toolText('forward')} busy={busy} disabled={!chosen} onPress={() => void send()} />
        <LinkButton title={t.cancel} onPress={onClose} />
      </View>
    </KeyboardAvoidingView>
  );
}
