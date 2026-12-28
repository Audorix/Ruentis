import { requestCameraPermissionsAsync } from 'expo-image-picker';
import { useEffect, useMemo, useRef, useState, type ComponentRef, type ReactNode } from 'react';
import { Alert, Modal, Pressable, ScrollView, Switch, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { AttachmentLimitsResponse, ConversationEntryResponse } from '@contracts';
import { insertMention, matchingCandidates, mentionQuery, type MentionCandidate } from '@shared/mentionRules';
import { toPlainText } from '@shared/messageFormat';
import { ApiError } from '@/api/client';
import { knockTwice, type LocalFile } from '@/api/knockTwice';
import { formatSize, pickDocuments, pickPhotos, takePhoto, uploadState, waitUntilReady } from '@/files';
import { isHidden } from '@/blocking';
import { Face } from '@/Face';
import { errorText, fill, hiddenText, mediaText, mentionText, messageText, planningTexts, sessionTime, t } from '@/i18n';
import { draftScope, type OutboxMessage } from '@/localStore';
import { caretAfter, mentionedIds } from '@/mentions';
import { useSession } from '@/session';
import { shareInbox } from '@/incomingShare';
import { appended } from '@/support';
import { usePalette } from '@/theme';
import { newClientMessageId } from '@/timeline';
import { allowed } from './permissions';
import { RichText } from './RichText';
import { TimeSheet } from './TimeSheet';
import { afterSheetMs } from './useAfterSheet';
import { useTypingSignal } from './useTyping';
import { VoiceNoteNotReady, VoiceNotePanel } from './VoiceNote';

/** Phase 132: a message chosen to be answered with a quote, or to be changed. */
export interface Composing {
  kind: 'reply' | 'edit';
  entry: ConversationEntryResponse;
}

interface Upload {
  key: string;
  name: string;
  id?: string;
  status: 'uploading' | 'waiting' | 'ready' | 'failed';
}

const draftKey = (body: string, replyToId: string | null) => `${body}|${replyToId ?? ''}`;

/**
 * Writes and sends messages, with photos and files uploaded first. Each message keeps its client
 * message id on every retry, so the server stores it once.
 *
 * Phase 73: the draft is kept on the device on every change and on the server shortly after, so it
 * survives closing the app and shows on other devices; messages wait in the device's outbox until
 * the server has them.
 *
 * Phase 132: the message being answered belongs to the draft. Changing a sent message uses the same
 * field for a moment and leaves the draft alone.
 */
export function Composer({
  conversationId,
  threadRootId,
  entries,
  conversationType,
  candidates,
  composing = null,
  onComposingEnd,
  knownClientIds,
  placeholder = t.messagePlaceholder,
  prepare,
  insert,
  onSaved,
  onError,
  onNotice,
}: {
  conversationId: string;
  /** Set inside a thread: replies go there, with the option to show them in the conversation too. */
  threadRootId?: string;
  /** What the screen shows, to find the quoted message and see changes to the edited one. */
  entries: readonly ConversationEntryResponse[];
  conversationType?: 'direct' | 'group' | 'website' | 'channel';
  /** Whom one may mention here; empty while not known. */
  candidates: readonly MentionCandidate[];
  composing?: Composing | null;
  /** The choice was taken over (a reply), saved or given up (an edit). */
  onComposingEnd: () => void;
  /** Client ids already in the timeline (a realtime event can arrive before the send call returns). */
  knownClientIds: ReadonlySet<string>;
  placeholder?: string;
  /** Phase 141: what must happen before a message or file can go out (taking part in a support case); nothing when it has. */
  prepare?: () => Promise<void> | undefined;
  /** Phase 141: text to put behind what is written; a new object each time. */
  insert?: { text: string } | null;
  onSaved: (entry: ConversationEntryResponse) => void;
  onError: (message: string | null) => void;
  /** Says for a moment that something went well. */
  onNotice: (message: string) => void;
}) {
  const { api, realtime, store, outbox, blocked } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const scope = draftScope(conversationId, threadRootId);
  const [draft, setDraft] = useState(() => store?.draft(scope)?.body ?? '');
  const [uploads, setUploads] = useState<Upload[]>([]);
  const [alsoInConversation, setAlsoInConversation] = useState(false);
  const [menu, setMenu] = useState(false);
  /** Phase 145: choosing when the message goes out. */
  const [later, setLater] = useState(false);
  /** Phase 139: a voice note is being recorded in the place of the text. */
  const [voice, setVoice] = useState(false);
  const limits = useRef<AttachmentLimitsResponse | null>(null);
  const [, setStoreVersion] = useState(0);

  useEffect(() => store?.subscribe(() => setStoreVersion((n) => n + 1)), [store]);

  // ---- Draft ----------------------------------------------------------------------------------
  const [replyToId, setReplyToId] = useState<string | null>(() => store?.draft(scope)?.replyToId ?? null);
  const typedHere = useRef(false);
  /** The draft the server has; null while not known. */
  const serverDraft = useRef<string | null>(null);
  const [draftReady, setDraftReady] = useState(false);
  const [draftRetry, setDraftRetry] = useState(0);

  useEffect(() => {
    if (!api || !store) return;
    let current = true;
    knockTwice.drafts(api).then(
      (all) => {
        if (!current) return;
        const saved = all.find((d) => d.conversationId === conversationId && (d.threadRootId ?? null) === (threadRootId ?? null));
        const local = store.draft(scope);
        serverDraft.current = saved ? draftKey(saved.body, saved.replyToId) : draftKey('', null);
        if (saved && (!local || local.synced || Date.parse(saved.updatedAtUtc) > local.savedAt)) {
          // The server's draft is newer (typed on another device, or this one was already saved).
          if (!typedHere.current) {
            setDraft(saved.body);
            setReplyToId(saved.replyToId);
          }
        } else if (!saved && local?.synced && !typedHere.current) {
          // Saved earlier, since sent or cleared on another device.
          setDraft('');
          setReplyToId(null);
        }
        setDraftReady(true);
      },
      () => {
        if (current) setDraftReady(true);
      },
    );
    return () => {
      current = false;
    };
  }, [api, store, conversationId, threadRootId, scope]);

  useEffect(() => {
    if (!draftReady || !api || !store) return;
    const body = draft;
    const reply = replyToId;
    const key = draftKey(body, reply);
    if (key === serverDraft.current) {
      store.setDraft(scope, { body, replyToId: reply, synced: true });
      return;
    }
    store.setDraft(scope, { body, replyToId: reply });
    const timer = setTimeout(() => {
      knockTwice.saveDraft(api, conversationId, { body, replyToId: reply, threadRootId: threadRootId ?? null }).then(
        () => {
          serverDraft.current = key;
          store.setDraft(scope, { body, replyToId: reply, synced: true });
        },
        () => undefined, // tried again on the next change or when the connection is back
      );
    }, 800);
    return () => clearTimeout(timer);
  }, [draft, replyToId, draftReady, draftRetry, api, store, scope, conversationId, threadRootId]);

  useEffect(() => realtime?.onReconnected(() => setDraftRetry((n) => n + 1)), [realtime]);

  const signal = useTypingSignal(conversationId, !!threadRootId);
  const [caret, setCaret] = useState(0);
  const changeDraft = (text: string) => {
    typedHere.current = true;
    signal?.changed(text);
    setCaret(caretAfter(draft, text));
    setDraft(text);
  };

  const latest = useRef({ draft, changeDraft, attach: async (_pick: () => Promise<LocalFile[]>) => {} });
  latest.current = { ...latest.current, draft, changeDraft };
  useEffect(() => {
    if (insert) latest.current.changeDraft(appended(latest.current.draft, insert.text));
  }, [insert]);

  // Phase 142: what another app shared, once the draft from the server is in the field.
  useEffect(() => {
    if (!draftReady || !api || threadRootId) return;
    const takeShare = () => {
      const share = shareInbox.take(conversationId);
      if (!share) return;
      if (share.text) latest.current.changeDraft(appended(latest.current.draft, share.text));
      if (share.files.length > 0) void latest.current.attach(async () => share.files);
    };
    takeShare();
    return shareInbox.subscribe(takeShare);
  }, [draftReady, api, conversationId, threadRootId]);

  // ---- Answering and changing a message (Phase 132) --------------------------------------------
  const input = useRef<ComponentRef<typeof TextInput>>(null);
  const editing = composing?.kind === 'edit' ? composing.entry : null;
  const [editText, setEditText] = useState('');
  const [saving, setSaving] = useState(false);
  /** The quoted message when the screen has not loaded it. */
  const [fetched, setFetched] = useState<ConversationEntryResponse | null>(null);
  const quoted = replyToId ? (entries.find((e) => e.id === replyToId) ?? (fetched?.id === replyToId ? fetched : null)) : null;
  const quotedMissing = !!replyToId && !quoted;

  useEffect(() => {
    if (!composing) return;
    if (composing.kind === 'reply') {
      typedHere.current = true;
      setReplyToId(composing.entry.id);
      onComposingEnd();
    } else {
      setEditText(composing.entry.body ?? '');
    }
    // Not cancelled when the choice is taken over: the field should still get the focus.
    setTimeout(() => input.current?.focus(), afterSheetMs + 50);
  }, [composing, onComposingEnd]);

  // Deleted meanwhile, by you on another device or by an administrator: nothing left to change.
  const editedIsGone = !!editing && !!entries.find((e) => e.id === editing.id)?.deletedAtUtc;
  useEffect(() => {
    if (editedIsGone) onComposingEnd();
  }, [editedIsGone, onComposingEnd]);

  useEffect(() => {
    if (!api || !replyToId || !quotedMissing) return;
    let current = true;
    knockTwice.message(api, conversationId, replyToId).then(
      (entry) => {
        if (current && entry) setFetched(entry);
      },
      () => undefined, // still sent with the draft; the bar shows no text
    );
    return () => {
      current = false;
    };
  }, [api, conversationId, replyToId, quotedMissing]);

  // ---- Mentions (Phase 137) --------------------------------------------------------------------
  const picked = useRef(new Map<string, string>());
  // Not while changing a sent message: the server notifies nobody then.
  const query = useMemo(() => (editing ? null : mentionQuery(draft, caret)), [editing, draft, caret]);
  const suggestions = useMemo(() => (query ? matchingCandidates(candidates, query) : []), [candidates, query]);
  const pick = (candidate: MentionCandidate) => {
    if (!query) return;
    const next = insertMention(draft, query, candidate);
    if (candidate.kind === 'user') picked.current.set(candidate.label, candidate.id);
    changeDraft(next.text);
    setCaret(next.caret);
    // Once the field shows the new text; at its end, the caret is there already.
    if (next.caret < next.text.length) setTimeout(() => input.current?.setSelection(next.caret, next.caret), 50);
  };

  const canSave = !!editing && !saving && (editText.trim().length > 0 || !!editing.attachments?.length || !!editing.documents?.length);
  const saveEdit = async () => {
    if (!api || !editing || !canSave) return;
    if (editText.trim() === (editing.body ?? '').trim()) {
      onComposingEnd();
      return;
    }
    setSaving(true);
    onError(null);
    try {
      onSaved(await knockTwice.edit(api, conversationId, editing.id, editText.trim()));
      onComposingEnd();
    } catch (err) {
      onError(errorText(err));
    } finally {
      setSaving(false);
    }
  };

  // ---- Outbox ---------------------------------------------------------------------------------
  const pending = (store?.outbox(conversationId) ?? []).filter((m) => (m.threadRootId ?? null) === (threadRootId ?? null));

  // A message already in the timeline (its realtime event can come before the send call returns) is done.
  useEffect(() => {
    const known = (store?.outbox(conversationId) ?? []).filter((m) => knownClientIds.has(m.clientMessageId)).map((m) => m.clientMessageId);
    if (known.length > 0) store?.remove(conversationId, known);
  }, [knownClientIds, store, conversationId]);

  useEffect(
    () =>
      outbox?.onDelivered((cid, entry) => {
        if (cid === conversationId && (entry.threadRootId ?? null) === (threadRootId ?? null)) onSaved(entry);
      }),
    [outbox, conversationId, threadRootId, onSaved],
  );

  const update = (key: string, change: Partial<Upload>) => setUploads((list) => list.map((u) => (u.key === key ? { ...u, ...change } : u)));

  const attach = async (pick: () => Promise<LocalFile[]>) => {
    setMenu(false);
    if (!api) return;
    let refused: LocalFile[] = [];
    try {
      limits.current ??= await knockTwice.limits(api);
      const picked = await pick();
      if (picked.length === 0) return;
      refused = picked;
      const max = limits.current.maxPerMessage;
      if (uploads.length + picked.length > max) {
        onError(t.tooMany(max));
        return;
      }
      const tooLarge = picked.find((f) => f.size !== undefined && f.size > limits.current!.maxFileSize);
      if (tooLarge) {
        onError(t.tooLarge(formatSize(limits.current.maxFileSize)));
        return;
      }
      onError(null);
      refused = [];
      for (const file of picked) void upload(file);
    } catch (err) {
      onError(errorText(err));
    } finally {
      refused.forEach((file) => file.discard?.());
    }
  };

  latest.current.attach = attach;

  const upload = async (file: LocalFile) => {
    if (!api) return;
    const key = newClientMessageId();
    setUploads((list) => [...list, { key, name: file.name, status: 'uploading' }]);
    try {
      await prepare?.();
      const saved = await knockTwice.upload(api, conversationId, file);
      const state = uploadState(saved.status);
      update(key, { id: saved.id, status: state });
      if (state === 'waiting') update(key, { status: await waitUntilReady(api, saved.id) });
    } catch (err) {
      update(key, { status: 'failed' });
      onError(errorText(err));
    } finally {
      file.discard?.();
    }
  };

  /** Phase 139: with the phone's own question for the camera, once the sheet is gone. */
  const photograph = async () => {
    await new Promise((resolve) => setTimeout(resolve, afterSheetMs));
    return (await allowed(requestCameraPermissionsAsync, t.cameraDenied)) ? takePhoto() : [];
  };

  /** Phase 139: a voice note goes out on its own, also as the answer to a quoted message; what is typed stays. */
  const sendVoiceNote = async (file: LocalFile, discarded: () => boolean) => {
    if (!api || !outbox) return;
    await prepare?.();
    const saved = await knockTwice.upload(api, conversationId, file);
    let state = uploadState(saved.status);
    if (state === 'waiting') state = await waitUntilReady(api, saved.id);
    if (state !== 'ready' || discarded()) {
      void knockTwice.discardUpload(api, saved.id).catch(() => undefined);
      if (discarded()) return;
      throw new VoiceNoteNotReady(saved.status);
    }
    typedHere.current = true;
    setReplyToId(null);
    onError(null);
    void outbox.send(conversationId, {
      clientMessageId: newClientMessageId(),
      body: '',
      replyToId,
      attachmentIds: [saved.id],
      threadRootId: threadRootId ?? null,
      alsoInConversation: !!threadRootId && alsoInConversation,
    });
  };

  const remove = (item: Upload) => {
    setUploads((list) => list.filter((u) => u.key !== item.key));
    if (api && item.id && item.status !== 'failed') void knockTwice.discardUpload(api, item.id).catch(() => undefined);
  };

  /** A message that did not go out: try again or remove it. */
  const unsent = (message: OutboxMessage) => {
    const reason = message.permanent ? errorText(new ApiError('http', message.errorCode ? { code: message.errorCode } : {})) : t.waitingToSend;
    Alert.alert(t.notSentTitle, reason, [
      { text: t.cancel, style: 'cancel' },
      { text: t.deleteMessage, style: 'destructive', onPress: () => store?.remove(conversationId, [message.clientMessageId]) },
      { text: t.tryAgain, onPress: () => void outbox?.deliver(conversationId, message.clientMessageId) },
    ]);
  };

  const busy = uploads.some((u) => u.status === 'uploading' || u.status === 'waiting');
  const ready = uploads.filter((u) => u.status === 'ready' && u.id).map((u) => u.id!);
  const [preparing, setPreparing] = useState(false);
  const canSend = !busy && !preparing && (draft.trim().length > 0 || ready.length > 0);

  const canSubmit = editing ? canSave : canSend;
  /** With nothing to send, the microphone takes the place of the button. */
  const offerVoice = !editing && draft.trim().length === 0 && uploads.length === 0;

  const send = () => {
    if (!canSend || !outbox) return;
    const first = prepare?.();
    if (!first) {
      sendNow();
      return;
    }
    // What is written stays as it is until then, and also when it fails.
    setPreparing(true);
    onError(null);
    first.then(sendNow, (err: unknown) => onError(errorText(err))).finally(() => setPreparing(false));
  };

  const written = () => {
    const body = draft.trim();
    return {
      body,
      replyToId,
      attachmentIds: ready,
      mentionUserIds: mentionedIds(body, candidates, picked.current),
      threadRootId: threadRootId ?? null,
      alsoInConversation: !!threadRootId && alsoInConversation,
    };
  };
  const handedOver = () => {
    picked.current.clear();
    signal?.stop();
    typedHere.current = true;
    setReplyToId(null);
    setDraft('');
    setUploads((list) => list.filter((u) => u.status !== 'ready'));
    onError(null);
  };

  const sendNow = () => {
    if (!outbox) return;
    const message = written();
    handedOver();
    void outbox.send(conversationId, { clientMessageId: newClientMessageId(), ...message });
  };

  /** Phase 145: the server keeps the message until then, so this needs a connection; until it has it, what is written stays. */
  const sendLater = async (at: Date) => {
    if (!api || !canSend) return;
    setPreparing(true);
    onError(null);
    try {
      await prepare?.();
      await knockTwice.schedule(api, conversationId, { ...written(), sendAtUtc: at.toISOString() });
      handedOver();
      onNotice(fill(planningTexts.scheduledFor, { time: sessionTime(at.toISOString()) }));
    } catch (err) {
      onError(errorText(err));
    } finally {
      setPreparing(false);
    }
  };

  return (
    <View>
      {pending.map((m) => (
        <Pressable
          key={m.clientMessageId}
          accessibilityRole={m.failed ? 'button' : undefined}
          disabled={!m.failed}
          onPress={() => unsent(m)}
          style={{ alignSelf: 'flex-end', maxWidth: '85%', margin: 8, marginBottom: 0, padding: 10, borderRadius: 12, backgroundColor: palette.mine, opacity: 0.7 }}
        >
          {!!m.body && <RichText text={m.body} />}
          {m.attachmentIds.length > 0 && <Text style={{ color: palette.muted }}>📎 {m.attachmentIds.length}</Text>}
          <Text style={{ color: m.failed ? palette.danger : palette.muted, fontSize: 12, marginTop: 4 }}>{!m.failed ? t.sending : m.permanent ? t.notSent : t.waitingToSend}</Text>
        </Pressable>
      ))}
      {editing ? (
        <ContextBar title={messageText('editing')} onCancel={onComposingEnd} />
      ) : (
        replyToId && (
          <ContextBar title={messageText('replyingTo', { name: quoted?.actor?.displayName ?? t.someone })} onCancel={() => setReplyToId(null)}>
            {!quoted ? null : quoted.deletedAtUtc ? t.deleted : isHidden(blocked, conversationType, quoted.actor) ? hiddenText.hidden : toPlainText(quoted.body) || '📎'}
          </ContextBar>
        )
      )}
      {!editing && uploads.length > 0 && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, paddingHorizontal: 8, paddingTop: 8 }}>
          {uploads.map((u) => (
            <Pressable
              key={u.key}
              accessibilityRole="button"
              accessibilityLabel={t.removeFile(u.name)}
              onPress={() => remove(u)}
              style={{ maxWidth: '100%', paddingHorizontal: 10, paddingVertical: 6, borderRadius: 14, borderWidth: 1, borderColor: u.status === 'failed' ? palette.danger : palette.border, backgroundColor: palette.surface }}
            >
              <Text numberOfLines={1} style={{ color: palette.text }}>
                {u.name} ✕
              </Text>
              {u.status !== 'ready' && (
                <Text style={{ color: u.status === 'failed' ? palette.danger : palette.muted, fontSize: 12 }}>
                  {u.status === 'uploading' ? t.uploading : u.status === 'waiting' ? t.scanning : t.uploadFailed}
                </Text>
              )}
            </Pressable>
          ))}
        </View>
      )}
      {threadRootId && !editing && (
        <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingHorizontal: 12, paddingTop: 6 }}>
          <Text style={{ color: palette.text, flexShrink: 1 }}>{t.alsoInConversation}</Text>
          <Switch accessibilityLabel={t.alsoInConversation} value={alsoInConversation} onValueChange={setAlsoInConversation} />
        </View>
      )}
      {suggestions.length > 0 && (
        <View accessibilityLabel={mentionText('suggestions')} style={{ marginHorizontal: 8, marginTop: 8, borderWidth: 1, borderColor: palette.border, borderRadius: 12, backgroundColor: palette.bg, overflow: 'hidden' }}>
          <ScrollView keyboardShouldPersistTaps="always" style={{ maxHeight: 208 }}>
            {suggestions.map((c) => (
              <Pressable
                key={c.id}
                accessibilityRole="button"
                onPress={() => pick(c)}
                style={({ pressed }) => ({ flexDirection: 'row', alignItems: 'center', gap: 10, minHeight: 52, paddingHorizontal: 12, backgroundColor: pressed ? palette.surface : palette.bg })}
              >
                {c.user && <Face user={c.user} />}
                <Text numberOfLines={1} style={{ flex: 1, color: palette.text, fontSize: 16 }}>
                  {c.kind === 'user' ? c.label : `@${c.label}`}
                  {c.kind !== 'user' && <Text style={{ color: palette.muted, fontSize: 13 }}>{` · ${mentionText(c.kind === 'here' ? 'hereHint' : 'everyoneHint')}`}</Text>}
                </Text>
              </Pressable>
            ))}
          </ScrollView>
        </View>
      )}
      {voice && !editing ? (
        <VoiceNotePanel
          limits={async () => (limits.current ??= await knockTwice.limits(api!))}
          onSend={sendVoiceNote}
          onClose={(problem) => {
            setVoice(false);
            onError(problem ?? null);
          }}
        />
      ) : (
        <View style={{ flexDirection: 'row', gap: 8, padding: 8, borderTopWidth: 1, borderTopColor: palette.border, marginTop: 8 }}>
          {!editing && (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={t.attach}
              onPress={() => setMenu(true)}
              style={{ justifyContent: 'center', alignItems: 'center', width: 40, borderRadius: 20, backgroundColor: palette.surface, borderWidth: 1, borderColor: palette.border }}
            >
              <Text style={{ color: palette.primary, fontSize: 22, fontWeight: '700' }}>+</Text>
            </Pressable>
          )}
          <TextInput
            ref={input}
            accessibilityLabel={editing ? messageText('editing') : placeholder}
            placeholder={placeholder}
            editable={!preparing}
            placeholderTextColor={palette.muted}
            value={editing ? editText : draft}
            onChangeText={editing ? setEditText : changeDraft}
            onSelectionChange={(event) => setCaret(event.nativeEvent.selection.end)}
            multiline
            style={{ flex: 1, maxHeight: 120, borderWidth: 1, borderColor: palette.border, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface }}
          />
          {offerVoice ? (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={mediaText('record')}
              disabled={!api}
              onPress={() => {
                onError(null);
                setVoice(true);
              }}
              style={{ justifyContent: 'center', alignItems: 'center', width: 48, minHeight: 40, borderRadius: 20, backgroundColor: palette.primary }}
            >
              <MicGlyph color={palette.onPrimary} />
            </Pressable>
          ) : (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={editing ? messageText('save') : t.send}
              accessibilityState={{ disabled: !canSubmit, busy: saving }}
              disabled={!canSubmit}
              onPress={editing ? () => void saveEdit() : send}
              {...(editing
                ? {}
                : {
                    onLongPress: () => setLater(true),
                    accessibilityActions: [{ name: 'longpress', label: planningTexts.sendLater }],
                    onAccessibilityAction: () => setLater(true),
                  })}
              style={{ justifyContent: 'center', paddingHorizontal: 16, borderRadius: 18, backgroundColor: palette.primary, opacity: canSubmit ? 1 : 0.5 }}
            >
              <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{editing ? messageText('save') : t.send}</Text>
            </Pressable>
          )}
        </View>
      )}
      <TimeSheet title={planningTexts.sendLater} visible={later} days={30} onPick={(at) => void sendLater(at)} onClose={() => setLater(false)} />
      <Modal visible={menu} transparent animationType="slide" onRequestClose={() => setMenu(false)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(false)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        <View style={{ backgroundColor: palette.bg, paddingTop: 8, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
          {[
            { label: t.camera, onPress: () => void attach(photograph) },
            { label: t.photos, onPress: () => void attach(pickPhotos) },
            { label: t.documents, onPress: () => void attach(pickDocuments) },
            {
              label: planningTexts.sendLater,
              onPress: () => {
                setMenu(false);
                if (canSend) setLater(true);
                else if (!busy) onNotice(t.writeFirst);
              },
            },
            { label: t.cancel, onPress: () => setMenu(false) },
          ].map((row) => (
            <Pressable key={row.label} accessibilityRole="button" onPress={row.onPress} style={{ paddingVertical: 14, paddingHorizontal: 20 }}>
              <Text style={{ color: palette.text, fontSize: 16 }}>{row.label}</Text>
            </Pressable>
          ))}
        </View>
      </Modal>
    </View>
  );
}

/** Drawn, because phones show the character for it as a coloured picture. */
function MicGlyph({ color }: { color: string }) {
  return (
    <View style={{ alignItems: 'center' }}>
      <View style={{ width: 8, height: 13, borderRadius: 4, backgroundColor: color }} />
      <View style={{ width: 14, height: 7, marginTop: -5, borderWidth: 2, borderTopWidth: 0, borderColor: color, borderBottomLeftRadius: 7, borderBottomRightRadius: 7 }} />
      <View style={{ width: 2, height: 3, backgroundColor: color }} />
    </View>
  );
}

/** Above the field: what is being answered or changed, with a way out. */
function ContextBar({ title, onCancel, children }: { title: string; onCancel: () => void; children?: ReactNode }) {
  const palette = usePalette();
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, marginHorizontal: 8, marginTop: 8, paddingStart: 10, borderStartWidth: 3, borderColor: palette.primary, backgroundColor: palette.surface }}>
      <View accessibilityLiveRegion="polite" style={{ flex: 1, paddingVertical: 6 }}>
        <Text numberOfLines={1} style={{ color: palette.primary, fontWeight: '600' }}>
          {title}
        </Text>
        {!!children && (
          <Text numberOfLines={1} style={{ color: palette.muted }}>
            {children}
          </Text>
        )}
      </View>
      <Pressable accessibilityRole="button" accessibilityLabel={t.cancel} onPress={onCancel} style={{ width: 44, height: 44, alignItems: 'center', justifyContent: 'center' }}>
        <Text style={{ color: palette.muted, fontSize: 18 }}>✕</Text>
      </Pressable>
    </View>
  );
}
