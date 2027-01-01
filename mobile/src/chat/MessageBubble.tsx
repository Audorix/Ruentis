import { Fragment, useState } from 'react';
import { Image, Linking, Pressable, Text, View } from 'react-native';
import type { ConversationEntryResponse, LinkedDocumentResponse, MessageAttachmentResponse, ReplyPreview } from '@contracts';
import { linksIn, type RichTextMentions } from '@shared/messageFormat';
import { type Author, withoutQuote } from '@/blocking';
import { Face } from '@/Face';
import { formatSize, isImage } from '@/files';
import { describeEntry, errorText, formatTime, hiddenText, languageName, namedWithBot, restoreText, t, toolText, webText } from '@/i18n';
import { usePalette } from '@/theme';
import { AudioPlayer, PlayGlyph } from './AudioPlayer';
import { RichText } from './RichText';
import { hasReacted } from './rules';
import type { Translated } from './translator';
import { VoiceText, type Transcription } from './useTranscriber';

export interface BubbleActions {
  /** Full URL of a file's content (images load with the cookie session). */
  contentUrl: (attachmentId: string) => string;
  /** Shows pictures and videos in the app, with the other pictures of the message, and hands other files to the phone. */
  openFile: (file: MessageAttachmentResponse, beside: readonly MessageAttachmentResponse[]) => void;
  /** Phase 139: brings a file to the phone, to be played there. */
  loadFile: (file: MessageAttachmentResponse) => Promise<string>;
  fail: (error: unknown) => void;
  toggleReaction: (entry: ConversationEntryResponse, emoji: string) => void;
  showActions: (entry: ConversationEntryResponse) => void;
  /** Phase 89: the message in the reader's language, once there is one. */
  translation?: (entry: ConversationEntryResponse) => Translated | undefined;
  /** Phase 92: voice notes as text. */
  transcription?: Transcription;
  /** Phase 137: whom to highlight in the text. */
  mentions?: (entry: ConversationEntryResponse) => RichTextMentions | undefined;
  /** Phase 131: whether the author is somebody you blocked, here. */
  isHidden?: (author: Author) => boolean;
  /** Phase 132: goes to the message a quote answers; absent where it cannot be shown. */
  openQuoted?: (messageId: string) => void;
  /** Phase 132: set for messages you deleted and can still bring back. */
  restore?: (entry: ConversationEntryResponse) => (() => void) | undefined;
  /** Phase 140: how far a message of yours got. */
  receipt?: (entry: ConversationEntryResponse) => string;
  /** Phase 140: shows the author's face beside each message. */
  faces?: boolean;
  /** Absent inside a thread. */
  openThread?: (entry: ConversationEntryResponse) => void;
  /** For event lines ("started the conversation" reads differently in a direct chat). */
  conversationType?: 'direct' | 'group' | 'website' | 'channel';
}

/** One timeline entry: a message with its files, reactions and thread summary, or an event line. */
export function MessageBubble({
  entry,
  mine,
  userId,
  actions,
  highlighted,
  ours = false,
}: {
  entry: ConversationEntryResponse;
  mine: boolean;
  userId?: string;
  actions: BubbleActions;
  /** Opened from search or Activity: shown with a border for a few seconds. */
  highlighted?: boolean;
  /** Phase 141: from a colleague to the customer, so on your side of a support case. */
  ours?: boolean;
}) {
  const palette = usePalette();
  const [shown, setShown] = useState(false);
  const hide = actions.isHidden ?? (() => false);
  if (entry.kind !== 'message') {
    return <Text style={{ color: palette.muted, fontSize: 12, textAlign: 'center' }}>{describeEntry(withoutQuote(entry, hide, hiddenText.hidden), actions.conversationType)}</Text>;
  }
  const deleted = !!entry.deletedAtUtc;
  if (!deleted && !shown && hide(entry.actor)) {
    return (
      <View style={{ alignSelf: 'flex-start', maxWidth: '85%', flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', columnGap: 12, padding: 10, borderRadius: 12, backgroundColor: palette.surface }}>
        <Text style={{ color: palette.muted, fontStyle: 'italic' }}>{hiddenText.hidden}</Text>
        <Pressable accessibilityRole="button" hitSlop={12} onPress={() => setShown(true)}>
          <Text style={{ color: palette.primary, fontWeight: '600' }}>{hiddenText.show}</Text>
        </Pressable>
      </View>
    );
  }
  const files = deleted ? [] : (entry.attachments ?? []);
  const documents = deleted ? [] : (entry.documents ?? []);
  const reactions = deleted ? [] : (entry.reactions ?? []);
  const thread = entry.thread;
  const restore = deleted ? actions.restore?.(entry) : undefined;
  const receipt = mine && !deleted ? actions.receipt?.(entry) : undefined;
  const face = !mine && !ours && actions.faces ? entry.actor : null;
  const side = mine || ours ? 'flex-end' : 'flex-start';
  const name = namedWithBot(entry.actor?.displayName ?? t.someone, entry.actor);
  const translated = actions.translation?.(entry);
  const parts = !deleted && (files.length > 0 || documents.length > 0 || !!entry.replyTo || !!translated?.text || linksIn(entry.body ?? '').length > 0 || /```/.test(entry.body ?? ''));
  const message = (
    <View style={{ alignSelf: side, maxWidth: face ? undefined : '85%', flexShrink: 1, gap: 4 }}>
      {/* A message with buttons in it is not one element: VoiceOver could not reach them. Its last line opens the menu then. */}
      <Pressable
        {...(parts || deleted
          ? { accessible: false }
          : { accessibilityActions: [{ name: 'longpress', label: t.messageActions }], onAccessibilityAction: () => actions.showActions(entry) })}
        accessibilityRole="none"
        disabled={deleted}
        onLongPress={() => actions.showActions(entry)}
        delayLongPress={350}
        style={{
          maxWidth: 640,
          padding: 10,
          borderRadius: 12,
          backgroundColor: mine ? palette.mine : palette.surface,
          gap: 6,
          borderWidth: 2,
          borderColor: highlighted ? palette.primary : 'transparent',
        }}
      >
        {!mine && <Text style={{ color: palette.primary, fontWeight: '700' }}>{name}</Text>}
        {entry.pinned && !deleted && <Text style={{ color: palette.muted, fontSize: 12 }}>📌 {t.pinned}</Text>}
        {entry.forwardedFrom && !deleted && (
          <Text style={{ color: palette.muted, fontSize: 12 }}>↪ {toolText('forwardedFrom', { name: entry.forwardedFrom.displayName })}</Text>
        )}
        {entry.replyTo && !deleted && (
          <Quote quote={entry.replyTo} hidden={hide(entry.replyTo.author)} onOpen={actions.openQuoted} onLongPress={() => actions.showActions(entry)} />
        )}
        {deleted ? (
          <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 12 }}>
            <Text style={{ color: palette.muted, fontStyle: 'italic' }}>{t.deleted}</Text>
            {restore && (
              <Pressable accessibilityRole="button" hitSlop={12} onPress={restore}>
                <Text style={{ color: palette.primary, fontWeight: '600' }}>{restoreText}</Text>
              </Pressable>
            )}
          </View>
        ) : (
          !!entry.body && <MessageText body={entry.body} translation={translated} mentions={actions.mentions?.(entry)} onLongPress={() => actions.showActions(entry)} />
        )}
        {!!entry.translatedTo && !entry.deletedAtUtc && (
          <Text style={{ color: palette.muted, fontSize: 12 }}>🌐 {webText('sentAs', { language: languageName(entry.translatedTo) })}</Text>
        )}
        {files.map((file) => (
          <Fragment key={file.id}>
            {file.kind === 'audio' ? (
              <AudioPlayer
                id={file.id}
                name={file.fileName}
                size={formatSize(file.size)}
                load={() => actions.loadFile(file)}
                onOpen={() => actions.openFile(file, files)}
                onError={actions.fail}
                onLongPress={() => actions.showActions(entry)}
              />
            ) : (
              <FileItem file={file} url={actions.contentUrl(file.id)} onOpen={() => actions.openFile(file, files)} onLongPress={() => actions.showActions(entry)} />
            )}
            {(file.kind === 'audio' || file.kind === 'video') && <VoiceText file={file} mine={mine} transcription={actions.transcription} />}
          </Fragment>
        ))}
        {documents.map((document) => (
          <DocumentItem key={document.url} document={document} />
        ))}
        <Text
          {...(parts ? { accessible: true, accessibilityRole: 'button', accessibilityLabel: `${t.messageActions}, ${name}, ${formatTime(entry.createdAtUtc)}${receipt ? `, ${receipt}` : ''}`, accessibilityActions: [{ name: 'activate' }], onAccessibilityAction: () => actions.showActions(entry) } : {})}
          style={{ color: palette.muted, fontSize: 11, alignSelf: 'flex-end' }}
        >
          {formatTime(entry.createdAtUtc)}
          {entry.editedAtUtc && !deleted ? ` · ${t.edited}` : ''}
          {entry.importedFrom && !deleted ? ` · ${t.imported(entry.importedFrom)}` : ''}
          {entry.automated && !deleted ? ` · ${t.automated}` : ''}
          {receipt ? ` · ${receipt}` : ''}
        </Text>
      </Pressable>
      {reactions.length > 0 && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, alignSelf: side }}>
          {reactions.map((r) => {
            const reacted = hasReacted(reactions, r.emoji, userId);
            return (
              <Pressable
                key={r.emoji}
                hitSlop={8}
                accessibilityRole="button"
                accessibilityLabel={t.reaction(r.emoji, r.count, reacted)}
                accessibilityState={{ selected: reacted }}
                onPress={() => actions.toggleReaction(entry, r.emoji)}
                style={{ flexDirection: 'row', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 12, borderWidth: 1, borderColor: reacted ? palette.primary : palette.border, backgroundColor: palette.bg }}
              >
                <Text>{r.emoji}</Text>
                <Text style={{ color: palette.text }}>{r.count}</Text>
              </Pressable>
            );
          })}
        </View>
      )}
      {actions.openThread && thread && thread.replyCount > 0 && (
        <Pressable accessibilityRole="button" hitSlop={8} onPress={() => actions.openThread?.(entry)} style={{ alignSelf: side, paddingVertical: 6 }}>
          <Text style={{ color: palette.primary, fontWeight: '600' }}>
            {t.replies(thread.replyCount)}
            {thread.unread ? ` · ${t.newReplies(thread.unread)}` : ''}
          </Text>
        </Pressable>
      )}
    </View>
  );
  if (!face) return message;
  return (
    <View style={{ alignSelf: 'flex-start', maxWidth: '92%', flexDirection: 'row', gap: 8 }}>
      <Face user={face} size={30} />
      {message}
    </View>
  );
}

/** The message this one answers; a tap goes there. */
function Quote({
  quote,
  hidden,
  onOpen,
  onLongPress,
}: {
  quote: ReplyPreview;
  /** Its author is somebody you blocked. */
  hidden: boolean;
  onOpen: ((messageId: string) => void) | undefined;
  onLongPress: () => void;
}) {
  const palette = usePalette();
  const name = quote.author?.displayName ?? t.someone;
  const note = quote.deleted ? t.deleted : hidden ? hiddenText.hidden : null;
  // A message with only files has no text to quote.
  const text = note ?? (quote.excerpt || '📎');
  return (
    <Pressable
      accessibilityRole={onOpen ? 'button' : undefined}
      accessibilityLabel={onOpen ? t.quoteOf(name, text) : undefined}
      disabled={!onOpen || quote.deleted}
      onPress={() => onOpen?.(quote.id)}
      onLongPress={onLongPress}
      delayLongPress={350}
      style={{ borderStartWidth: 3, borderColor: palette.primary, paddingStart: 8, paddingVertical: 2 }}
    >
      <Text numberOfLines={1} style={{ color: palette.primary, fontSize: 13, fontWeight: '600' }}>
        {name}
      </Text>
      <Text numberOfLines={2} style={{ color: palette.muted, fontSize: 13, fontStyle: note ? 'italic' : 'normal' }}>
        {text}
      </Text>
    </Pressable>
  );
}

/** A message's text: as written, or translated with the original one tap away. */
function MessageText({ body, translation, mentions, onLongPress }: { body: string; translation: Translated | undefined; mentions: RichTextMentions | undefined; onLongPress: () => void }) {
  const palette = usePalette();
  const [showOriginal, setShowOriginal] = useState(false);
  const small = { color: palette.muted, fontSize: 12 };
  const text = (value: string) => <RichText text={value} mentions={mentions} onLongPress={onLongPress} />;
  const same = translation?.text?.trim() === body.trim();
  if (!translation?.text || same) {
    return (
      <>
        {text(body)}
        {translation && !translation.automatic && same && <Text style={small}>{webText('same', { language: languageName(translation.language) })}</Text>}
        {translation && !translation.automatic && translation.text === undefined && translation.error === undefined && <Text style={small}>{webText('working')}</Text>}
        {translation?.error !== undefined && (
          <Text accessibilityRole="alert" style={{ color: palette.danger, fontSize: 12 }}>
            {webText('failed')} {errorText(translation.error)}
          </Text>
        )}
      </>
    );
  }
  return (
    <>
      {text(translation.text)}
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 8 }}>
        <Text style={small}>🌐 {webText('done', { language: languageName(translation.language) })}</Text>
        <Pressable accessibilityRole="button" accessibilityState={{ expanded: showOriginal }} hitSlop={8} onPress={() => setShowOriginal((shown) => !shown)}>
          <Text style={{ color: palette.primary, fontSize: 12, fontWeight: '600' }}>{webText(showOriginal ? 'hideOriginal' : 'showOriginal')}</Text>
        </Pressable>
      </View>
      {showOriginal && (
        <View accessibilityLabel={webText('original')} style={{ borderStartWidth: 2, borderColor: palette.primary, paddingStart: 8 }}>
          {text(body)}
        </View>
      )}
    </>
  );
}

/** Phases 81 and 82: a document on a company drive. It opens there, with the reader's own access. */
function DocumentItem({ document }: { document: LinkedDocumentResponse }) {
  const palette = usePalette();
  const drive = document.provider === 'google' ? 'Google Drive' : 'OneDrive / SharePoint';
  return (
    <Pressable
      accessibilityRole="link"
      accessibilityLabel={t.openDocument(document.name, drive)}
      disabled={!/^https:\/\//i.test(document.url)}
      onPress={() => void Linking.openURL(document.url).catch(() => undefined)}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 8, padding: 8, borderRadius: 8, backgroundColor: palette.bg, borderWidth: 1, borderColor: palette.border }}
    >
      <Text style={{ fontSize: 20 }}>🔗</Text>
      <View style={{ flexShrink: 1 }}>
        <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600' }}>
          {document.name}
        </Text>
        <Text style={{ color: palette.muted, fontSize: 12 }}>{drive}</Text>
      </View>
    </Pressable>
  );
}

export function FileItem({ file, url, onOpen, onLongPress }: { file: Pick<MessageAttachmentResponse, 'fileName' | 'contentType' | 'kind' | 'size'>; url: string; onOpen: () => void; onLongPress?: () => void }) {
  const palette = usePalette();
  if (isImage(file)) {
    return (
      <Pressable accessibilityRole="imagebutton" accessibilityLabel={t.openFile(file.fileName)} onPress={onOpen} onLongPress={onLongPress} delayLongPress={350}>
        <Image source={{ uri: url }} resizeMode="cover" resizeMethod="resize" style={{ width: 220, height: 220, borderRadius: 8, backgroundColor: palette.border }} />
      </Pressable>
    );
  }
  const video = file.kind === 'video';
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={video ? t.playNamed(file.fileName) : t.openFile(file.fileName)}
      onPress={onOpen}
      onLongPress={onLongPress}
      delayLongPress={350}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 8, padding: 8, borderRadius: 8, backgroundColor: palette.bg, borderWidth: 1, borderColor: palette.border }}
    >
      {video ? (
        <View style={{ width: 40, height: 40, borderRadius: 20, alignItems: 'center', justifyContent: 'center', backgroundColor: palette.primary }}>
          <PlayGlyph color={palette.onPrimary} />
        </View>
      ) : (
        <Text style={{ fontSize: 20 }}>📄</Text>
      )}
      <View style={{ flexShrink: 1 }}>
        <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600' }}>
          {file.fileName}
        </Text>
        <Text style={{ color: palette.muted, fontSize: 12 }}>{formatSize(file.size)}</Text>
      </View>
    </Pressable>
  );
}
