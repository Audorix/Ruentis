import { Modal, Pressable, ScrollView, Text, useWindowDimensions, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse, MessageAttachmentResponse } from '@contracts';
import { linksIn } from '@shared/messageFormat';
import { contactText, hiddenText, languageName, messageText, planningTexts, savedTexts, t, toolText, webText } from '@/i18n';
import { SheetBack } from '@/components';
import { layout, usePalette } from '@/theme';
import { openLink } from './RichText';
import { hasReacted, quickEmoji } from './rules';

export interface MessageActionHandlers {
  toggleReaction: (entry: ConversationEntryResponse, emoji: string) => void;
  /** Phase 132: answers with a quote; absent inside a thread. */
  reply?: (entry: ConversationEntryResponse) => void;
  forward?: (entry: ConversationEntryResponse) => void;
  /** Absent for a message without text. */
  copy?: (entry: ConversationEntryResponse) => void;
  /** Phase 129: absent in website chats. */
  copyLink?: (entry: ConversationEntryResponse) => void;
  edit?: (entry: ConversationEntryResponse) => void;
  remove?: (entry: ConversationEntryResponse) => void;
  /** Absent inside a thread or on a thread reply. */
  openThread?: (entry: ConversationEntryResponse) => void;
  /** Phase 89: into the reader's language; absent when this message cannot be translated. */
  translate?: { language: string; run: (entry: ConversationEntryResponse) => void };
  /** Phase 145: only for yourself. */
  toggleSaved: (entry: ConversationEntryResponse) => void;
  remind: (entry: ConversationEntryResponse) => void;
  togglePin?: (entry: ConversationEntryResponse) => void;
  toggleFilePin?: (file: MessageAttachmentResponse) => void;
  /** Phase 131: absent for your own messages. */
  report?: (entry: ConversationEntryResponse) => void;
  block?: (entry: ConversationEntryResponse) => void;
  unblock?: (entry: ConversationEntryResponse) => void;
}

/** The long-press sheet: react, answer, forward, copy, change or delete the message, and pin it or its files for everyone. */
export function MessageActions({
  entry,
  userId,
  pinnedFileIds,
  handlers,
  onClose,
}: {
  entry: ConversationEntryResponse | null;
  userId?: string;
  pinnedFileIds: ReadonlySet<string>;
  handlers: MessageActionHandlers;
  onClose: () => void;
}) {
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const { height } = useWindowDimensions();
  const run = (action: () => void) => {
    onClose();
    action();
  };
  return (
    <Modal visible={!!entry} transparent animationType="slide" onRequestClose={onClose}>
      <SheetBack onPress={onClose} />
      {entry && (
        <View accessibilityLabel={t.messageActions} style={{ backgroundColor: palette.bg, paddingTop: 12, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16, ...layout.sheet }}>
          <View style={{ flexDirection: 'row', justifyContent: 'space-around', paddingHorizontal: 12, paddingBottom: 8 }}>
            {quickEmoji.map((emoji) => {
              const reacted = hasReacted(entry.reactions, emoji, userId);
              return (
                <Pressable
                  key={emoji}
                  accessibilityRole="button"
                  accessibilityLabel={emoji}
                  accessibilityState={{ selected: reacted }}
                  onPress={() => run(() => handlers.toggleReaction(entry, emoji))}
                  style={{ padding: 8, borderRadius: 24, backgroundColor: reacted ? palette.mine : palette.surface }}
                >
                  <Text style={{ fontSize: 26 }}>{emoji}</Text>
                </Pressable>
              );
            })}
          </View>
          <ScrollView style={{ maxHeight: height * 0.6 }} bounces={false}>
            {handlers.reply && <Row label={messageText('reply')} onPress={() => run(() => handlers.reply!(entry))} />}
            {handlers.openThread && !entry.threadRootId && <Row label={t.replyInThread} onPress={() => run(() => handlers.openThread!(entry))} />}
            {handlers.forward && <Row label={toolText('forward')} onPress={() => run(() => handlers.forward!(entry))} />}
            {!entry.deletedAtUtc && linksIn(entry.body ?? '').slice(0, 3).map((href) => <Row key={href} label={t.openLink(href)} onPress={() => run(() => openLink(href))} />)}
            {handlers.copy && <Row label={t.copyText} onPress={() => run(() => handlers.copy!(entry))} />}
            {handlers.copyLink && !entry.deletedAtUtc && <Row label={toolText('copyLink')} onPress={() => run(() => handlers.copyLink!(entry))} />}
            {handlers.edit && <Row label={messageText('edit')} onPress={() => run(() => handlers.edit!(entry))} />}
            {handlers.translate && (
              <Row label={webText('action', { language: languageName(handlers.translate.language) })} onPress={() => run(() => handlers.translate!.run(entry))} />
            )}
            {!entry.deletedAtUtc && (
              <>
                <Row label={entry.saved ? savedTexts.unsave : savedTexts.save} onPress={() => run(() => handlers.toggleSaved(entry))} />
                <Row label={planningTexts.remindMe} onPress={() => run(() => handlers.remind(entry))} />
              </>
            )}
            {handlers.togglePin && <Row label={entry.pinned ? t.unpin : t.pin} onPress={() => run(() => handlers.togglePin!(entry))} />}
            {handlers.toggleFilePin &&
              (entry.attachments ?? []).map((file) => (
                <Row
                  key={file.id}
                  label={pinnedFileIds.has(file.id) ? t.unpinFile(file.fileName) : t.pinFile(file.fileName)}
                  onPress={() => run(() => handlers.toggleFilePin!(file))}
                />
              ))}
            {handlers.remove && <Row label={messageText('delete')} onPress={() => run(() => handlers.remove!(entry))} danger />}
            {handlers.report && <Row label={hiddenText.report} onPress={() => run(() => handlers.report!(entry))} />}
            {handlers.block && <Row label={contactText('blockNamed', { name: entry.actor?.displayName ?? '' })} onPress={() => run(() => handlers.block!(entry))} />}
            {handlers.unblock && <Row label={t.unblockNamed(entry.actor?.displayName ?? '')} onPress={() => run(() => handlers.unblock!(entry))} />}
          </ScrollView>
          <Row label={t.cancel} onPress={onClose} muted />
        </View>
      )}
    </Modal>
  );
}

function Row({ label, onPress, muted, danger }: { label: string; onPress: () => void; muted?: boolean; danger?: boolean }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      style={({ pressed }) => ({ paddingVertical: 14, paddingHorizontal: 20, backgroundColor: pressed ? palette.surface : 'transparent' })}
    >
      <Text numberOfLines={3} style={{ color: danger ? palette.danger : muted ? palette.muted : palette.text, fontSize: 16 }}>
        {label}
      </Text>
    </Pressable>
  );
}
