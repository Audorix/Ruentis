import { useEffect, useRef, useState, type ComponentRef, type ReactNode } from 'react';
import { Alert, Modal, Pressable, Switch, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { AttachmentLimitsResponse, ConversationEntryResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { knockTwice, type LocalFile } from '@/api/knockTwice';
import { formatSize, pickDocuments, pickPhotos, uploadState, waitUntilReady } from '@/files';
import { isHidden } from '@/blocking';
import { errorText, hiddenText, messageText, t } from '@/i18n';
import { draftScope, type OutboxMessage } from '@/localStore';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { newClientMessageId } from '@/timeline';
import { afterSheetMs } from './useAfterSheet';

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
  composing = null,
  onComposingEnd,
  knownClientIds,
  onSaved,
  onError,
}: {
  conversationId: string;
  /** Set inside a thread: replies go there, with the option to show them in the conversation too. */
  threadRootId?: string;
  /** What the screen shows, to find the quoted message and see changes to the edited one. */
  entries: readonly ConversationEntryResponse[];
  conversationType?: 'direct' | 'group' | 'website' | 'channel';
  composing?: Composing | null;
  /** The choice was taken over (a reply), saved or given up (an edit). */
  onComposingEnd: () => void;
  /** Client ids already in the timeline (a realtime event can arrive before the send call returns). */
  knownClientIds: ReadonlySet<string>;
  onSaved: (entry: ConversationEntryResponse) => void;
  onError: (message: string | null) => void;
}) {
  const { api, realtime, store, outbox, blocked } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const scope = draftScope(conversationId, threadRootId);
  const [draft, setDraft] = useState(() => store?.draft(scope)?.body ?? '');
  const [uploads, setUploads] = useState<Upload[]>([]);
  const [alsoInConversation, setAlsoInConversation] = useState(false);
  const [menu, setMenu] = useState(false);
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

  const changeDraft = (text: string) => {
    typedHere.current = true;
    setDraft(text);
  };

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
    try {
      limits.current ??= await knockTwice.limits(api);
      const picked = await pick();
      if (picked.length === 0) return;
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
      for (const file of picked) void upload(file);
    } catch (err) {
      onError(errorText(err));
    }
  };

  const upload = async (file: LocalFile) => {
    if (!api) return;
    const key = newClientMessageId();
    setUploads((list) => [...list, { key, name: file.name, status: 'uploading' }]);
    try {
      const saved = await knockTwice.upload(api, conversationId, file);
      const state = uploadState(saved.status);
      update(key, { id: saved.id, status: state });
      if (state === 'waiting') update(key, { status: await waitUntilReady(api, saved.id) });
    } catch (err) {
      update(key, { status: 'failed' });
      onError(errorText(err));
    }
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
  const canSend = !busy && (draft.trim().length > 0 || ready.length > 0);

  const canSubmit = editing ? canSave : canSend;

  const send = () => {
    if (!canSend || !outbox) return;
    const body = draft.trim();
    typedHere.current = true;
    setReplyToId(null);
    setDraft('');
    setUploads((list) => list.filter((u) => u.status !== 'ready'));
    onError(null);
    void outbox.send(conversationId, {
      clientMessageId: newClientMessageId(),
      body,
      replyToId,
      attachmentIds: ready,
      threadRootId: threadRootId ?? null,
      alsoInConversation: !!threadRootId && alsoInConversation,
    });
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
          {!!m.body && <Text style={{ color: palette.text }}>{m.body}</Text>}
          {m.attachmentIds.length > 0 && <Text style={{ color: palette.muted }}>📎 {m.attachmentIds.length}</Text>}
          <Text style={{ color: m.failed ? palette.danger : palette.muted, fontSize: 12, marginTop: 4 }}>{!m.failed ? t.sending : m.permanent ? t.notSent : t.waitingToSend}</Text>
        </Pressable>
      ))}
      {editing ? (
        <ContextBar title={messageText('editing')} onCancel={onComposingEnd} />
      ) : (
        replyToId && (
          <ContextBar title={messageText('replyingTo', { name: quoted?.actor?.displayName ?? t.someone })} onCancel={() => setReplyToId(null)}>
            {!quoted ? null : quoted.deletedAtUtc ? t.deleted : isHidden(blocked, conversationType, quoted.actor) ? hiddenText.hidden : quoted.body || '📎'}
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
          accessibilityLabel={editing ? messageText('editing') : t.messagePlaceholder}
          placeholder={t.messagePlaceholder}
          placeholderTextColor={palette.muted}
          value={editing ? editText : draft}
          onChangeText={editing ? setEditText : changeDraft}
          multiline
          style={{ flex: 1, maxHeight: 120, borderWidth: 1, borderColor: palette.border, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface }}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={editing ? messageText('save') : t.send}
          accessibilityState={{ disabled: !canSubmit, busy: saving }}
          disabled={!canSubmit}
          onPress={editing ? () => void saveEdit() : send}
          style={{ justifyContent: 'center', paddingHorizontal: 16, borderRadius: 18, backgroundColor: palette.primary, opacity: canSubmit ? 1 : 0.5 }}
        >
          <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{editing ? messageText('save') : t.send}</Text>
        </Pressable>
      </View>
      <Modal visible={menu} transparent animationType="slide" onRequestClose={() => setMenu(false)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(false)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        <View style={{ backgroundColor: palette.bg, paddingTop: 8, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
          {[
            { label: t.photos, onPress: () => void attach(pickPhotos) },
            { label: t.documents, onPress: () => void attach(pickDocuments) },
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
