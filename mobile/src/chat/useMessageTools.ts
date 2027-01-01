import * as Clipboard from 'expo-clipboard';
import { router } from 'expo-router';
import { useCallback, useEffect, useMemo, useState, type Dispatch, type SetStateAction } from 'react';
import { Alert } from 'react-native';
import type { ConversationDetailResponse, ConversationEntryResponse, ConversationSummaryResponse, MessageAttachmentResponse } from '@contracts';
import { messageHref } from '@shared/notificationRules';
import { mentionCandidates, mentionsOf } from '@shared/mentionRules';
import { ruentis } from '@/api/ruentis';
import { canReport, isHidden } from '@/blocking';
import { downloadFile } from '@/files';
import { deleteText, errorText, fill, planningTexts, receiptText, savedTexts, sessionTime, t, toolText } from '@/i18n';
import type { ReceiptEvent, ReceiptType } from '@/realtime/realtime';
import { receiptOf, withReceipt } from '@/receipts';
import { useSession } from '@/session';
import { upsertEntry } from '@/timeline';
import type { Composing } from './Composer';
import type { BubbleActions } from './MessageBubble';
import type { MessageActionHandlers } from './MessageActions';
import type { SafetyTarget } from './SafetySheet';
import { asDeleted, canDelete, canEdit, canPinIn, hasReacted, withReactions } from './rules';
import { showFile } from './showFile';
import { afterSheetMs } from './useAfterSheet';
import { useTranscriber } from './useTranscriber';
import { useTranslator } from './useTranslator';

/**
 * What a message can do in a conversation or thread screen: open files, react, pin for everyone,
 * translate, open its thread, and since Phase 132 be answered, forwarded, copied, edited and deleted. Live reaction changes update the entries too.
 */
export function useMessageTools(
  conversationId: string,
  entries: readonly ConversationEntryResponse[],
  setEntries: Dispatch<SetStateAction<ConversationEntryResponse[]>>,
  setError: (message: string | null) => void,
  options: { inThread?: boolean; alwaysVisible?: string; openQuoted?: (messageId: string) => void } = {},
) {
  const { api, server, realtime, user, copy: offline, blocked } = useSession();
  const [conversation, setConversation] = useState<ConversationSummaryResponse | null>(() => offline.list()?.find((c) => c.id === conversationId) ?? null);
  const [detail, setDetail] = useState<ConversationDetailResponse | null>(null);
  const [pinnedFileIds, setPinnedFileIds] = useState<ReadonlySet<string>>(new Set());
  const [selected, setSelected] = useState<ConversationEntryResponse | null>(null);
  const [safety, setSafety] = useState<SafetyTarget | null>(null);
  const [composing, setComposing] = useState<Composing | null>(null);
  const endComposing = useCallback(() => setComposing(null), []);
  const [forwarding, setForwarding] = useState<ConversationEntryResponse | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [reminding, setReminding] = useState<ConversationEntryResponse | null>(null);
  /** What you deleted here and can still restore. */
  const [deletedByMe, setDeletedByMe] = useState<{ windowDays: number; ids: ReadonlySet<string> }>({ windowDays: 0, ids: new Set() });
  const canPin = canPinIn(conversation);

  useEffect(() => {
    if (!notice) return;
    const timer = setTimeout(() => setNotice(null), 3000);
    return () => clearTimeout(timer);
  }, [notice]);

  const refreshDeleted = useCallback(async () => {
    if (!api) return;
    // Older servers do not keep deleted messages.
    const kept = await ruentis.deletedMessages(api, conversationId).catch(() => null);
    if (kept) setDeletedByMe({ windowDays: kept.windowDays, ids: new Set(kept.items.map((m) => m.id)) });
  }, [api, conversationId]);

  const refreshFilePins = useCallback(async () => {
    if (!api) return;
    const pins = await ruentis.filePins(api, conversationId).catch(() => null);
    if (pins) setPinnedFileIds(new Set(pins.map((p) => p.file.file.id)));
  }, [api, conversationId]);

  useEffect(() => {
    if (!api) return;
    const loadDetail = () =>
      void ruentis.detail(api, conversationId).then(
        (d) => {
          setConversation(d.conversation);
          setDetail(d);
        },
        () => undefined,
      );
    const load = () => {
      loadDetail();
      void refreshFilePins();
      void refreshDeleted();
    };
    load();
    if (!realtime) return;
    // Its name, your role or what notifies you changed (Phase 136).
    const offUpdated = realtime.onConversationUpdated((event) => {
      if (event.conversationId === conversationId && (event.change === 'updated' || event.change === 'members')) {
        loadDetail();
      }
    });
    // Phase 140: together, because a large channel sends hundreds of them for one message.
    let receipts: [ReceiptType, ReceiptEvent][] = [];
    let timer: ReturnType<typeof setTimeout> | null = null;
    const offReceipt = realtime.onReceipt((type, event) => {
      if (event.conversationId !== conversationId) return;
      receipts.push([type, event]);
      timer ??= setTimeout(() => {
        const arrived = receipts;
        receipts = [];
        timer = null;
        setDetail((current) => current && arrived.reduce((next, [kind, receipt]) => withReceipt(next, kind, receipt), current));
      }, 300);
    });
    const offReconnect = realtime.onReconnected(load);
    return () => {
      offUpdated();
      offReceipt();
      if (timer) clearTimeout(timer);
      offReconnect();
    };
  }, [api, realtime, conversationId, refreshFilePins, refreshDeleted]);

  useEffect(() => {
    if (!realtime) return;
    return realtime.onReaction((event) => {
      if (event.conversationId === conversationId) setEntries((list) => withReactions(list, event.messageId, event.reactions));
    });
  }, [realtime, conversationId, setEntries]);

  // Phase 137: whom you may mention, and the current names of those mentioned.
  const candidates = useMemo(() => mentionCandidates(detail, user?.id ?? ''), [detail, user?.id]);
  const names = useMemo(() => new Map(detail?.participants.map((p) => [p.user.id, p.user.displayName])), [detail]);

  const fail = useCallback((err: unknown) => setError(errorText(err)), [setError]);

  const translation = useTranslator(conversationId, entries, fail, options.alwaysVisible);
  const { translator } = translation;
  const transcription = useTranscriber(conversationId, entries);

  const toggleReaction = useCallback(
    (entry: ConversationEntryResponse, emoji: string) => {
      if (!api) return;
      const reacted = !hasReacted(entry.reactions, emoji, user?.id);
      ruentis.setReaction(api, conversationId, entry.id, emoji, reacted).then((reactions) => setEntries((list) => withReactions(list, entry.id, reactions)), fail);
    },
    [api, conversationId, user?.id, setEntries, fail],
  );

  const togglePin = useCallback(
    (entry: ConversationEntryResponse) => {
      if (!api) return;
      const pinned = !entry.pinned;
      ruentis.setPinned(api, conversationId, entry.id, pinned).then(() => setEntries((list) => list.map((e) => (e.id === entry.id ? { ...e, pinned } : e))), fail);
    },
    [api, conversationId, setEntries, fail],
  );

  const toggleSaved = useCallback(
    (entry: ConversationEntryResponse) => {
      if (!api) return;
      const saved = !entry.saved;
      ruentis.setSaved(api, conversationId, entry.id, saved).then(() => {
        setEntries((list) => list.map((e) => (e.id === entry.id ? { ...e, saved } : e)));
        setNotice(saved ? savedTexts.saved : savedTexts.unsaved);
      }, fail);
    },
    [api, conversationId, setEntries, fail],
  );

  const remindAt = (at: Date) => {
    if (!api || !reminding) return;
    ruentis.remind(api, conversationId, reminding.id, at.toISOString()).then(() => setNotice(fill(planningTexts.reminderSet, { time: sessionTime(at.toISOString()) })), fail);
  };

  const toggleFilePin = useCallback(
    (file: MessageAttachmentResponse) => {
      if (!api) return;
      ruentis.setFilePinned(api, conversationId, file.id, !pinnedFileIds.has(file.id)).then(() => void refreshFilePins(), fail);
    },
    [api, conversationId, pinnedFileIds, refreshFilePins, fail],
  );

  const restore = useCallback(
    (entry: ConversationEntryResponse) => {
      if (!api) return;
      ruentis.restore(api, conversationId, entry.id).then((restored) => {
        setEntries((list) => upsertEntry(list, restored));
        void refreshDeleted();
      }, fail);
    },
    [api, conversationId, setEntries, refreshDeleted, fail],
  );

  const openThread = useCallback(
    (entry: ConversationEntryResponse) => router.push({ pathname: '/conversations/[id]/thread/[messageId]', params: { id: conversationId, messageId: entry.id } }),
    [conversationId],
  );

  const bubble: BubbleActions = useMemo(
    () => ({
      contentUrl: (attachmentId) => api?.url(ruentis.contentPath(attachmentId)) ?? '',
      openFile: (file, beside) => {
        if (api) showFile(api, file, beside).catch(fail);
      },
      loadFile: async (file) => {
        if (!api) throw new Error('Signed out');
        return downloadFile(api, file);
      },
      fail,
      toggleReaction,
      showActions: setSelected,
      translation: (entry) => translator.find(entry),
      transcription,
      mentions: (entry) => mentionsOf(entry, names, user?.id ?? ''),
      isHidden: (author) => isHidden(blocked, conversation?.type, author),
      restore: (entry) => (deletedByMe.ids.has(entry.id) ? () => restore(entry) : undefined),
      ...(detail && user && !options.inThread ? { receipt: (entry) => receiptText(receiptOf(entry, detail.participants, user.id, detail.conversation.type)) } : {}),
      // In a chat of two, its title shows who it is.
      ...(conversation && conversation.type !== 'direct' ? { faces: true } : {}),
      ...(options.openQuoted ? { openQuoted: options.openQuoted } : {}),
      ...(options.inThread ? {} : { openThread }),
      ...(conversation ? { conversationType: conversation.type } : {}),
    }),
    [api, fail, toggleReaction, openThread, options.inThread, options.openQuoted, conversation, translator, transcription, blocked, deletedByMe, restore, names, detail, user],
  );

  // Phase 131: about the message the actions are open for.
  const aboutAuthor = (kind: SafetyTarget['kind']) => (entry: ConversationEntryResponse) =>
    setSafety({ kind, person: entry.actor!, conversationId, messageId: entry.id, organizationName: conversation?.organizationName ?? null });
  const unblock = (entry: ConversationEntryResponse) => {
    if (api) ruentis.unblock(api, entry.actor!.id).catch(fail);
  };
  const reportable = !!selected && canReport(selected, conversation?.type, user?.id);

  // Phase 132: the text as it is shown, so the translation when there is one.
  const copy = (entry: ConversationEntryResponse) =>
    void Clipboard.setStringAsync(translator.find(entry)?.text ?? entry.body ?? '').then((copied) => setNotice(copied ? t.copied : null), fail);
  // Phase 129: the web app's address, which also works for people without the app.
  const copyLink = (entry: ConversationEntryResponse) =>
    void Clipboard.setStringAsync(`${server}${messageHref(conversationId, entry)}`).then(
      (copied) => setNotice(toolText(copied ? 'linkCopied' : 'linkNotCopied')),
      () => setNotice(toolText('linkNotCopied')),
    );
  const remove = (entry: ConversationEntryResponse) => {
    const { title, text, action } = deleteText(deletedByMe.windowDays);
    const confirmed = () => {
      if (!api) return;
      ruentis.deleteMessage(api, conversationId, entry.id).then(() => {
        setEntries((list) => list.map((e) => (e.id === entry.id && !e.deletedAtUtc ? asDeleted(e, new Date().toISOString()) : e)));
        void refreshDeleted();
      }, fail);
    };
    setTimeout(
      () =>
        Alert.alert(title, text, [
          { text: t.cancel, style: 'cancel' },
          { text: action, style: 'destructive', onPress: confirmed },
        ]),
      afterSheetMs,
    );
  };
  const open = !!conversation && !conversation.archivedAtUtc;

  const handlers: MessageActionHandlers = {
    toggleReaction,
    toggleSaved,
    remind: setReminding,
    ...(open && !options.inThread ? { reply: (entry) => setComposing({ kind: 'reply', entry }) } : {}),
    ...(conversation && conversation.type !== 'website' ? { forward: setForwarding, copyLink } : {}),
    ...(selected?.body ? { copy } : {}),
    ...(open && selected && canEdit(selected, user?.id, Date.now()) ? { edit: (entry) => setComposing({ kind: 'edit', entry }) } : {}),
    ...(selected && canDelete(selected, user?.id, conversation) ? { remove } : {}),
    ...(options.inThread ? {} : { openThread }),
    ...(selected && translator.canTranslate(selected) && !translator.find(selected)?.text ? { translate: { language: translator.language, run: translation.translate } } : {}),
    ...(canPin ? { togglePin, toggleFilePin } : {}),
    ...(reportable ? { report: aboutAuthor('report'), ...(blocked.has(selected.actor!.id) ? { unblock } : selected.actor!.bot ? {} : { block: aboutAuthor('block') }) } : {}),
  };

  return {
    composing,
    endComposing,
    forwarding,
    closeForward: () => setForwarding(null),
    forwarded: () => {
      setForwarding(null);
      setNotice(toolText('forwarded'));
    },
    notice,
    notify: setNotice,
    reminding,
    remindAt,
    closeReminding: () => setReminding(null),
    translation,
    conversation,
    detail,
    canPin,
    candidates,
    bubble,
    handlers,
    pinnedFileIds,
    selected,
    closeActions: () => setSelected(null),
    safety,
    closeSafety: () => setSafety(null),
    userId: user?.id,
  };
}
