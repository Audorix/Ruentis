import { useHeaderHeight } from 'expo-router/react-navigation';
import { requestCameraPermissionsAsync } from 'expo-image-picker';
import { Redirect, router, Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, FlatList, KeyboardAvoidingView, Modal, Platform, Pressable, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { AttachmentLimitsResponse, PrivateAttachmentResponse, PrivateChatResponse, PrivateMessageResponse } from '@contracts';
import { ApiError, type ApiClient } from '@/api/client';
import { knockTwice, type LocalFile } from '@/api/knockTwice';
import { appLock } from '@/appLock';
import { AudioPlayer } from '@/chat/AudioPlayer';
import { FileItem } from '@/chat/MessageBubble';
import { allowed } from '@/chat/permissions';
import { playback } from '@/chat/player';
import { PrivatePage, privateHeader, PrivatePerson, PrivateRules, styles } from '@/chat/PrivateParts';
import { showFile } from '@/chat/showFile';
import { afterSheetMs } from '@/chat/useAfterSheet';
import { DangerButton, ErrorText, LinkButton, OutlineButton, PrimaryButton } from '@/components';
import { clearPrivateFiles, downloadFile, formatSize, isImage, pickDocuments, pickPhotos, takePhoto, type OpenableFile } from '@/files';
import { errorText, fill, formatTime, privateTexts as texts, t } from '@/i18n';
import { eraseLocal } from '@/localFile';
import { PendingMessage, withMessages } from '@/privateChats';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { privatePalette as colors } from '@/theme';
import { newClientMessageId } from '@/timeline';

type EndReason = keyof typeof texts.endReasons;
const endReason = (reason: string | null): EndReason => (reason && reason in texts.endReasons ? (reason as EndReason) : 'ended');

interface Upload {
  key: string;
  name: string;
  id?: string;
  failed?: boolean;
}

/**
 * One private chat (Phase 144): the invitation, the messages, and why it ended. What was said lives in
 * this screen's memory only; leaving it or the end of the chat erases it and the files opened from it.
 */
export default function PrivateChatScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  // Another chat, opened from a notification, starts from nothing.
  return <PrivateChat key={id} id={id} />;
}

function PrivateChat({ id }: { id: string }) {
  const { api, realtime, user } = useSession();
  const [chat, setChat] = useState<PrivateChatResponse | null>(null);
  const [messages, setMessages] = useState<PrivateMessageResponse[]>([]);
  const [ended, setEnded] = useState<EndReason | null>(null);
  const [draft, setDraft] = useState('');
  const [uploads, setUploads] = useState<Upload[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const over = useRef(false);
  const [pending] = useState(() => new PendingMessage(newClientMessageId));
  const me = user?.id ?? '';

  const erase = useCallback(() => {
    playback.stop();
    clearPrivateFiles(id);
  }, [id]);

  const finish = useCallback(
    (reason: EndReason) => {
      if (over.current) return;
      over.current = true;
      setMessages([]);
      setDraft('');
      setUploads([]);
      setChat(null);
      setError(null);
      setEnded(reason);
      erase();
    },
    [erase],
  );

  const received = useCallback(
    (list: readonly PrivateMessageResponse[]) => {
      if (over.current) return;
      setMessages((current) => withMessages(current, list));
      if (pending.arrived(list, me)) {
        setDraft('');
        setUploads([]);
      }
    },
    [me, pending],
  );

  const fail = useCallback(
    (err: unknown) => {
      if (over.current) return;
      if (err instanceof ApiError && err.code === 'private_chat_not_found') finish('gone');
      else setError(errorText(err));
    },
    [finish],
  );

  const load = useCallback(async () => {
    if (!api || over.current) return;
    try {
      const detail = await knockTwice.privateChat(api, id);
      if (over.current) return;
      setChat(detail.chat);
      received(detail.messages);
      setError(null);
    } catch (err) {
      fail(err);
    }
  }, [api, id, received, fail]);
  useEffect(() => void load(), [load]);

  useEffect(() => {
    if (!realtime) return;
    const offs = [
      realtime.onPrivateMessage((event) => {
        if (event.chatId !== id) return;
        received([event.message]);
        // The room left for files changed.
        if (event.message.attachments.length > 0) void load();
      }),
      realtime.onPrivateChat((event) => {
        if (event.chatId !== id) return;
        if (event.status === 'ended') finish(endReason(event.reason));
        else void load();
      }),
      realtime.onReconnected(() => void load()),
    ];
    return () => offs.forEach((off) => off());
  }, [realtime, id, load, finish, received]);

  useEffect(() => {
    const show = appLock.conceal();
    return () => {
      over.current = true;
      show();
      erase();
    };
  }, [erase]);

  if (!user || !api) return <Redirect href="/" />;

  const act = async (action: () => Promise<unknown>) => {
    if (busy) return;
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      fail(err);
    } finally {
      setBusy(false);
    }
  };
  const end = (reason: EndReason) =>
    act(async () => {
      await knockTwice.endPrivateChat(api, id);
      finish(reason);
    });

  if (ended) {
    return (
      <PrivatePage>
        <Stack.Screen options={{ title: texts.title, headerRight: undefined, ...privateHeader }} />
        <View accessibilityLiveRegion="polite" style={{ gap: 14 }}>
          <Text accessibilityRole="header" style={styles.title}>
            {texts.endedTitle}
          </Text>
          <Text style={styles.text}>{texts.endReasons[ended]}</Text>
          <Text style={styles.text}>{texts.erased}</Text>
        </View>
        <PrimaryButton title={texts.backToConversations} onPress={() => router.dismissTo('/conversations')} />
      </PrivatePage>
    );
  }

  if (!chat) {
    return (
      <PrivatePage>
        <Stack.Screen options={{ title: texts.title, headerRight: undefined, ...privateHeader }} />
        <ConnectionBanner />
        {error ? <ErrorText>{error}</ErrorText> : <ActivityIndicator color={colors.primary} />}
      </PrivatePage>
    );
  }

  const name = chat.counterpart?.displayName ?? t.someone;
  if (chat.status === 'invited') {
    const expires = fill(texts.expiresAt, { time: formatTime(chat.invitationExpiresAtUtc) });
    return (
      <PrivatePage>
        <Stack.Screen options={{ title: texts.invitedTitle, headerRight: undefined, ...privateHeader }} />
        <ConnectionBanner />
        {chat.counterpart && <PrivatePerson user={chat.counterpart} status={chat.isInitiator ? texts.status.awaiting : texts.status.invitation} />}
        <Text accessibilityRole="header" style={styles.title}>
          {fill(chat.isInitiator ? texts.waitingTitle : texts.invitation, { name })}
        </Text>
        <Text style={styles.text}>{chat.isInitiator ? fill(texts.waitingSent, { name }) : `${texts.invitationLead} ${texts.nothingUntilAccept}`}</Text>
        <Text style={styles.muted}>{expires}</Text>
        <PrivateRules initiator={chat.isInitiator ? null : name} />
        {error && <ErrorText>{error}</ErrorText>}
        {chat.isInitiator ? (
          <DangerButton
            title={texts.cancelInvitation}
            busy={busy}
            onPress={() =>
              Alert.alert(texts.cancelConfirmTitle, fill(texts.cancelConfirmText, { name }), [
                { text: texts.keepWaiting, style: 'cancel' },
                { text: texts.cancelInvitation, style: 'destructive', onPress: () => void end('ended') },
              ])
            }
          />
        ) : (
          <>
            <PrimaryButton title={texts.accept} busy={busy} onPress={() => void act(async () => setChat(await knockTwice.acceptPrivateChat(api, id)))} />
            <OutlineButton title={texts.decline} disabled={busy} onPress={() => void end('declined')} />
          </>
        )}
      </PrivatePage>
    );
  }

  const askEnd = () =>
    Alert.alert(texts.endConfirmTitle, `${fill(texts.endConfirmText, { name })} ${texts.endCannotUndo}`, [
      { text: texts.keepChatting, style: 'cancel' },
      { text: texts.end, style: 'destructive', onPress: () => void end('ended') },
    ]);
  const send = () =>
    act(async () => {
      const body = draft.trim();
      const attachmentIds = uploads.flatMap((u) => u.id ?? []);
      received([await knockTwice.sendPrivateMessage(api, id, { clientMessageId: pending.idFor(body, attachmentIds), body, attachmentIds })]);
    });

  return (
    <PrivatePage scroll={false}>
      <Stack.Screen
        options={{
          title: name,
          ...privateHeader,
          headerRight: chat.isInitiator
            ? () => (
                <Pressable accessibilityRole="button" disabled={busy} hitSlop={12} onPress={askEnd}>
                  <Text style={{ color: colors.danger, fontSize: 16, fontWeight: '600' }}>{texts.end}</Text>
                </Pressable>
              )
            : undefined,
        }}
      />
      <ConnectionBanner />
      <Room api={api} chat={chat} me={me} messages={messages} draft={draft} setDraft={setDraft} uploads={uploads} setUploads={setUploads} busy={busy} error={error} setError={setError} fail={fail} send={() => void send()} />
    </PrivatePage>
  );
}

function Room({ api, chat, me, messages, draft, setDraft, uploads, setUploads, busy, error, setError, fail, send }: {
  api: ApiClient;
  chat: PrivateChatResponse;
  me: string;
  messages: readonly PrivateMessageResponse[];
  draft: string;
  setDraft: (text: string) => void;
  uploads: readonly Upload[];
  setUploads: (change: (list: Upload[]) => Upload[]) => void;
  busy: boolean;
  error: string | null;
  setError: (message: string | null) => void;
  fail: (error: unknown) => void;
  send: () => void;
}) {
  const insets = useSafeAreaInsets();
  const headerHeight = useHeaderHeight();
  const [menu, setMenu] = useState(false);
  const limits = useRef<AttachmentLimitsResponse | null>(null);
  const initiator = chat.initiator?.displayName ?? t.someone;
  const uploading = uploads.some((u) => !u.id && !u.failed);
  const canSend = !busy && !uploading && (draft.trim().length > 0 || uploads.some((u) => u.id));

  const upload = async (file: LocalFile) => {
    const key = newClientMessageId();
    const change = (next: Partial<Upload>) => setUploads((list) => list.map((u) => (u.key === key ? { ...u, ...next } : u)));
    setUploads((list) => [...list, { key, name: file.name }]);
    try {
      change({ id: (await knockTwice.uploadPrivateFile(api, chat.id, file)).id });
    } catch (err) {
      change({ failed: true });
      fail(err);
    } finally {
      eraseLocal(file.uri);
    }
  };
  const attach = async (pick: () => Promise<LocalFile[]>) => {
    setMenu(false);
    await new Promise((resolve) => setTimeout(resolve, afterSheetMs));
    let picked: LocalFile[] = [];
    try {
      limits.current ??= await knockTwice.limits(api);
      picked = await pick();
      const max = limits.current.maxPerMessage;
      const problem =
        uploads.length + picked.length > max ? t.tooMany(max) : picked.some((f) => (f.size ?? 0) > chat.maxFileSize) ? t.tooLarge(formatSize(chat.maxFileSize)) : null;
      setError(problem);
      if (!problem) {
        for (const file of picked) void upload(file);
        picked = [];
      }
    } catch (err) {
      fail(err);
    } finally {
      picked.forEach((file) => eraseLocal(file.uri));
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={headerHeight} style={{ flex: 1 }}>
      <View style={{ paddingHorizontal: 16, paddingVertical: 8, gap: 2, borderBottomWidth: 1, borderColor: colors.border, backgroundColor: colors.surface }}>
        <Text style={[styles.muted, { fontSize: 13, lineHeight: 18 }]}>
          🔒 {texts.tagline}. {chat.isInitiator ? texts.bannerMine : fill(texts.bannerTheirs, { name: initiator })}.
        </Text>
        {chat.usedBytes > 0 && <Text style={[styles.muted, { fontSize: 12, lineHeight: 16 }]}>{fill(texts.memoryUse, { used: formatSize(chat.usedBytes), max: formatSize(chat.maxBytes) })}</Text>}
      </View>
      <FlatList
        accessibilityLabel={texts.history}
        inverted={messages.length > 0}
        data={[...messages].reverse()}
        keyExtractor={(m) => m.id}
        keyboardShouldPersistTaps="handled"
        style={{ flex: 1 }}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListEmptyComponent={<Text style={[styles.muted, { textAlign: 'center', padding: 24 }]}>{texts.empty}</Text>}
        renderItem={({ item }) => <Bubble api={api} chatId={chat.id} message={item} mine={item.authorId === me} fail={fail} />}
      />
      {error && (
        <View style={{ paddingHorizontal: 12, paddingBottom: 8 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      {uploads.length > 0 && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, paddingHorizontal: 8 }}>
          {uploads.map((u) => (
            <Pressable
              key={u.key}
              accessibilityRole="button"
              accessibilityLabel={t.removeFile(u.name)}
              onPress={() => setUploads((list) => list.filter((x) => x.key !== u.key))}
              style={{ maxWidth: '100%', paddingHorizontal: 10, paddingVertical: 6, borderRadius: 14, borderWidth: 1, borderColor: u.failed ? colors.danger : colors.border, backgroundColor: colors.surface }}
            >
              <Text numberOfLines={1} style={{ color: colors.text }}>
                {u.name} ✕
              </Text>
              {!u.id && <Text style={{ color: u.failed ? colors.danger : colors.muted, fontSize: 12 }}>{u.failed ? t.uploadFailed : t.uploading}</Text>}
            </Pressable>
          ))}
        </View>
      )}
      <View style={{ flexDirection: 'row', gap: 8, padding: 8 }}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={t.attach}
          onPress={() => setMenu(true)}
          style={{ justifyContent: 'center', alignItems: 'center', width: 40, borderRadius: 20, backgroundColor: colors.surface, borderWidth: 1, borderColor: colors.border }}
        >
          <Text style={{ color: colors.primary, fontSize: 22, fontWeight: '700' }}>+</Text>
        </Pressable>
        <TextInput
          accessibilityLabel={texts.placeholder}
          placeholder={texts.placeholder}
          placeholderTextColor={colors.muted}
          value={draft}
          onChangeText={setDraft}
          editable={!busy}
          multiline
          maxLength={4000}
          autoComplete="off"
          importantForAutofill="no"
          style={{ flex: 1, maxHeight: 120, borderWidth: 1, borderColor: colors.border, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: colors.text, backgroundColor: colors.surface }}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityState={{ disabled: !canSend, busy }}
          disabled={!canSend}
          onPress={send}
          style={{ justifyContent: 'center', paddingHorizontal: 16, borderRadius: 18, backgroundColor: colors.primary, opacity: canSend ? 1 : 0.5 }}
        >
          <Text style={{ color: colors.onPrimary, fontWeight: '700' }}>{t.send}</Text>
        </Pressable>
      </View>
      <Modal visible={menu} transparent animationType="slide" onRequestClose={() => setMenu(false)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(false)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        <View style={{ backgroundColor: colors.surface, padding: 8, paddingBottom: insets.bottom + 8 }}>
          <LinkButton title={t.camera} onPress={() => void attach(async () => ((await allowed(requestCameraPermissionsAsync, t.cameraDenied)) ? takePhoto() : []))} />
          <LinkButton title={t.photos} onPress={() => void attach(pickPhotos)} />
          <LinkButton title={t.documents} onPress={() => void attach(pickDocuments)} />
          <LinkButton title={t.cancel} onPress={() => setMenu(false)} />
        </View>
      </Modal>
    </KeyboardAvoidingView>
  );
}

function Bubble({ api, chatId, message, mine, fail }: { api: ApiClient; chatId: string; message: PrivateMessageResponse; mine: boolean; fail: (error: unknown) => void }) {
  const files = message.attachments.map((file): OpenableFile => ({ ...file, privateChat: chatId }));
  return (
    <View style={{ alignSelf: mine ? 'flex-end' : 'flex-start', maxWidth: '85%', padding: 10, gap: 6, borderRadius: 12, backgroundColor: mine ? colors.mine : colors.surface }}>
      {!mine && <Text style={{ color: colors.primary, fontWeight: '700' }}>{message.author?.displayName ?? t.someone}</Text>}
      {!!message.body && (
        <Text selectable style={{ color: colors.text, fontSize: 16 }}>
          {message.body}
        </Text>
      )}
      {files.map((file) => (
        <PrivateFile key={file.id} api={api} file={file} onOpen={() => void showFile(api, file, files).catch(fail)} fail={fail} />
      ))}
      <Text style={{ color: colors.muted, fontSize: 11, alignSelf: 'flex-end' }}>{formatTime(message.createdAtUtc)}</Text>
    </View>
  );
}

/** Pictures come from the app's own copy, which is erased with the chat: the phone would keep those it loads by address. */
function PrivateFile({ api, file, onOpen, fail }: { api: ApiClient; file: OpenableFile; onOpen: () => void; fail: (error: unknown) => void }) {
  const [uri, setUri] = useState<string | null>(null);
  const image = isImage(file);
  useEffect(() => {
    if (!image) return;
    let current = true;
    downloadFile(api, file).then(
      (local) => current && setUri(local),
      (err: unknown) => current && fail(err),
    );
    return () => {
      current = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, file.id, image]);
  if (file.kind === 'audio') return <AudioPlayer id={file.id} name={file.fileName} size={formatSize(file.size)} load={() => downloadFile(api, file)} onOpen={onOpen} onError={fail} />;
  if (image && !uri) return <View accessible accessibilityLabel={t.loading} style={{ width: 220, height: 220, borderRadius: 8, backgroundColor: colors.border }} />;
  return <FileItem file={file as PrivateAttachmentResponse} url={uri ?? ''} onOpen={onOpen} />;
}
