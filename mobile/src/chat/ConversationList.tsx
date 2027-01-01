import { Redirect, Stack, router, useFocusEffect, type Href } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { FlatList, Platform, Pressable, RefreshControl, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { ConversationSummaryResponse, PrivateChatResponse } from '@contracts';
import { chatList, conversationDrafts, dueReminders } from '@/activity';
import { isHidden } from '@/blocking';
import { isUnreachable } from '@/api/client';
import { ruentis, type DraftResponse } from '@/api/ruentis';
import { CopyrightNotice, ErrorText, LinkButton, PrimaryButton } from '@/components';
import { channelText, contactText, countText, errorText, fill, formatTime, hiddenText, namedWithBot, onlineText, privateTexts, support, t } from '@/i18n';
import { ConversationFace, useOnline } from '@/Face';
import { incomingRequests } from '@/people';
import { invitationsIn } from '@/privateChats';
import { ServerBar } from '@/ServerLinks';
import { useSession } from '@/session';
import { supportOrganizations } from '@/support';
import { privatePalette, usePalette } from '@/theme';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';

/**
 * The conversation list, most recent first, kept current by realtime updates. Shows each
 * conversation's draft and messages still waiting to be sent (Phase 73). With `archive` it lists
 * the person's own archive instead (Phase 77).
 */
export function ConversationScreenList({ archive = false }: { archive?: boolean }) {
  // Again on coming back from a conversation: its draft and unread count changed.
  const [visits, setVisits] = useState(0);
  useFocusEffect(useCallback(() => setVisits((n) => n + 1), []));
  return (
    <>
      <Stack.Screen
        options={{
          title: archive ? t.archiveTitle : t.chats,
          headerRight: archive ? undefined : () => <LinkButton title={t.settings} onPress={() => router.push('/settings')} />,
        }}
      />
      <ConnectionBanner />
      <ConversationList archive={archive} visits={visits} />
    </>
  );
}

/** As high as the phone's own title bar, which stands beside it. */
const headerHeight = Platform.OS === 'android' ? 64 : 50;

/** Phase 146: beside the open page on a tablet, `openId` is the chat shown there. */
export function ConversationList({ archive = false, visits, open = router.push, openId = null, beside = false }: {
  archive?: boolean;
  /** Rises each time the list is looked at again. */
  visits: number;
  open?: (href: Href) => void;
  openId?: string | null;
  beside?: boolean;
}) {
  const { api, realtime, user, store, outbox, copy, blocked, brandingRemoved } = useSession();
  const palette = usePalette();
  const online = useOnline();
  // The list kept on the phone, until the server's arrives (Phase 133).
  const [kept] = useState(() => copy.list());
  const [items, setItems] = useState<ConversationSummaryResponse[] | null>(() => kept && chatList(kept, archive));
  const [serverDrafts, setServerDrafts] = useState<DraftResponse[]>([]);
  const [mentions, setMentions] = useState(0);
  /** Phase 145: reminders whose time came and that are not done. */
  const [due, setDue] = useState(0);
  const [requests, setRequests] = useState(0);
  const [invitations, setInvitations] = useState(0);
  const [archivedCount, setArchivedCount] = useState(() => (kept ? chatList(kept, true).length : 0));
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  /** Phase 144: running private chats, and those you are invited to. */
  const [privateChats, setPrivateChats] = useState<PrivateChatResponse[]>([]);
  /** Phase 141: customers nobody has taken yet; null for people without a support inbox. */
  const [waiting, setWaiting] = useState<number | null>(null);
  const [storeVersion, setStoreVersion] = useState(0);

  useEffect(() => store?.subscribe(() => setStoreVersion((n) => n + 1)), [store]);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const drafts = useMemo(() => conversationDrafts(serverDrafts, store), [serverDrafts, store, storeVersion]);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const list = await ruentis.conversations(api);
      copy.saveList(list);
      setItems(chatList(list, archive));
      setArchivedCount(chatList(list, true).length);
      setError(null);
    } catch (err) {
      // With a list to show, the banner about the connection says enough.
      setError(isUnreachable(err) && copy.list() ? null : errorText(err));
    }
    // Optional extras: a failure leaves the list as it is.
    ruentis.drafts(api).then(setServerDrafts, () => undefined);
    ruentis.unreadMentions(api).then(setMentions, () => undefined);
    ruentis.reminders(api).then((all) => setDue(dueReminders(all).length), () => undefined);
    ruentis.contactRequests(api).then((all) => setRequests(incomingRequests(all).length), () => undefined);
    Promise.all([ruentis.invitations(api), ruentis.guestInvitations(api)]).then(([a, b]) => setInvitations(a.length + b.length), () => undefined);
  }, [api, archive, copy]);

  const loadSupport = useCallback(async () => {
    if (!api || archive) return;
    const desks = supportOrganizations(await ruentis.organizations(api));
    if (desks.length === 0) {
      setWaiting(null);
      return;
    }
    setWaiting((current) => current ?? 0);
    const inboxes = await Promise.all(desks.map((o) => ruentis.supportInbox(api, o.id, { status: 'open', assignment: 'unassigned', take: 1 }).catch(() => null)));
    setWaiting(inboxes.reduce((sum, inbox) => sum + (inbox?.counts.unassignedOpen ?? 0), 0));
  }, [api, archive]);
  useEffect(() => {
    void loadSupport().catch(() => undefined);
  }, [loadSupport, visits]);
  useEffect(() => {
    if (!realtime) return;
    let timer: ReturnType<typeof setTimeout> | null = null;
    const soon = () => {
      timer ??= setTimeout(() => {
        timer = null;
        void loadSupport().catch(() => undefined);
      }, 500);
    };
    const offs = [realtime.onConversationUpdated((event) => event.change === 'inbox' && soon()), realtime.onReconnected(soon)];
    return () => {
      offs.forEach((off) => off());
      if (timer) clearTimeout(timer);
    };
  }, [realtime, loadSupport]);

  const loadPrivate = useCallback(() => {
    if (api && !archive) ruentis.privateChats(api).then(setPrivateChats, () => undefined);
  }, [api, archive]);
  useEffect(loadPrivate, [loadPrivate, visits]);
  useEffect(() => {
    if (!realtime) return;
    const offs = [realtime.onPrivateChat(loadPrivate), realtime.onReconnected(loadPrivate)];
    return () => offs.forEach((off) => off());
  }, [realtime, loadPrivate]);

  // A message from the outbox went out (for example, when the app started again).
  useEffect(() => outbox?.onDelivered(() => void load()), [outbox, load]);

  useEffect(() => {
    void load();
  }, [load, visits]);

  useEffect(() => {
    if (!realtime) return;
    const offMessage = realtime.onMessage(() => void load());
    const offUpdated = realtime.onConversationUpdated(() => void load());
    const offContacts = realtime.onContactsChanged(() => void load());
    const offInvitations = realtime.onInvitationsChanged(() => void load());
    const offReconnect = realtime.onReconnected(() => void load());
    const offPlanning = realtime.onPlanning((event) => event.kind === 'reminders' && void load());
    const offDue = realtime.onReminderDue(() => void load());
    return () => {
      offPlanning();
      offDue();
      offMessage();
      offUpdated();
      offContacts();
      offInvitations();
      offReconnect();
    };
  }, [realtime, load]);

  if (!user) return <Redirect href="/" />;
  const invitedBy = invitationsIn(privateChats);
  const privateText = invitedBy.length === 1 ? fill(privateTexts.inviteToast, { name: invitedBy[0]!.counterpart?.displayName ?? t.someone }) : invitedBy.length > 1 ? `${privateTexts.invitesLabel} (${invitedBy.length})` : privateTexts.listTitle;
  const isOnline = (c: ConversationSummaryResponse) => !!c.counterpart && online.has(c.counterpart.id);
  const unsent = (conversationId: string) => store?.outbox(conversationId).length ?? 0;
  const lastText = (c: ConversationSummaryResponse) =>
    c.lastMessage?.deleted ? t.deleted : isHidden(blocked, c.type, c.lastMessage?.author) ? hiddenText.hidden : c.lastMessage?.excerpt || (c.lastMessage ? t.fileOnly : '');
  /** The second line, for screen readers. */
  const summary = (c: ConversationSummaryResponse) =>
    unsent(c.id) > 0 ? t.unsentCount(unsent(c.id)) : drafts.has(c.id) ? `${t.draft}: ${drafts.get(c.id)!}` : lastText(c);

  return (
    <View style={{ flex: 1 }}>
      {beside && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', justifyContent: 'space-between', columnGap: 12, minHeight: headerHeight, paddingHorizontal: 16 }}>
          <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 20, fontWeight: '700' }}>
            {t.chats}
          </Text>
          <LinkButton title={t.settings} onPress={() => open('/settings')} />
        </View>
      )}
      {!archive && <ServerBar open={open} />}
      {archive && <Text style={{ color: palette.muted, paddingHorizontal: 16, paddingVertical: 10 }}>{t.archiveHint}</Text>}
      {!archive && (
      <View style={{ gap: 8, paddingHorizontal: 12, paddingVertical: 8, borderBottomWidth: 1, borderBottomColor: palette.border }}>
        <Pressable
          accessibilityRole="search"
          accessibilityLabel={t.search}
          onPress={() => open('/search')}
          style={{ justifyContent: 'center', borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 9, backgroundColor: palette.surface }}
        >
          <Text numberOfLines={1} style={{ color: palette.muted }}>
            {t.search}
          </Text>
        </Pressable>
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
        <CountButton
          title={contactText('title')}
          count={requests}
          onPress={() => open(requests > 0 ? { pathname: '/contacts', params: { tab: 'requests' } } : '/contacts')}
        />
        <CountButton title={channelText('title')} count={0} onPress={() => open('/channels')} />
        <CountButton title={t.activity} count={mentions + due} onPress={() => open('/activity')} />
        </View>
        {waiting !== null && (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={waiting > 0 ? `${support.title}, ${t.supportWaiting(waiting)}` : support.title}
            onPress={() => open('/support')}
            style={({ pressed }) => ({ flexDirection: 'row', justifyContent: 'space-between', borderRadius: 10, borderWidth: 1, borderColor: palette.border, paddingHorizontal: 12, paddingVertical: 10, backgroundColor: waiting > 0 ? palette.mine : palette.bg, opacity: pressed ? 0.7 : 1 })}
          >
            <Text style={{ color: waiting > 0 ? palette.text : palette.primary, fontWeight: '600' }}>{support.title}</Text>
            <Text style={{ color: palette.text }}>{waiting > 0 ? `${t.supportWaiting(waiting)} ›` : '›'}</Text>
          </Pressable>
        )}
        {privateChats.length > 0 && (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={privateText}
            onPress={() => open(privateChats.length === 1 ? { pathname: '/private/[id]', params: { id: privateChats[0]!.id } } : '/private')}
            style={({ pressed }) => ({ flexDirection: 'row', justifyContent: 'space-between', gap: 8, borderRadius: 10, borderWidth: 1, borderColor: privatePalette.border, paddingHorizontal: 12, paddingVertical: 10, backgroundColor: privatePalette.bg, opacity: pressed ? 0.7 : 1 })}
          >
            <Text style={{ flexShrink: 1, color: privatePalette.text, fontWeight: '600' }}>🔒 {privateText}</Text>
            <Text style={{ color: privatePalette.text }}>›</Text>
          </Pressable>
        )}
        {invitations > 0 && (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={countText('invitations', invitations)}
            onPress={() => open('/invitations')}
            style={({ pressed }) => ({ flexDirection: 'row', justifyContent: 'space-between', borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, backgroundColor: palette.mine, opacity: pressed ? 0.7 : 1 })}
          >
            <Text style={{ color: palette.text, fontWeight: '600' }}>{countText('invitations', invitations)}</Text>
            <Text style={{ color: palette.text }}>›</Text>
          </Pressable>
        )}
      </View>
      )}
      {error && (
        <View style={{ padding: 12 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      <View style={{ flex: 1 }}>
      <FlatList
        data={items ?? []}
        keyExtractor={(c) => c.id}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void load().finally(() => setRefreshing(false));
            }}
          />
        }
        contentContainerStyle={archive ? undefined : { paddingBottom: 76 }}
        ListEmptyComponent={
          <View style={{ padding: 24, gap: 16 }}>
            <Text style={{ color: palette.muted }}>{items === null ? t.loading : archive ? t.archiveEmpty : t.noChats}</Text>
            {items !== null && !archive && <PrimaryButton title={t.newChat} onPress={() => open('/contacts')} />}
          </View>
        }
        ListFooterComponent={
          !archive && archivedCount > 0 ? (
            <View style={{ alignItems: 'center', paddingVertical: 8 }}>
              <LinkButton title={t.archiveLink(archivedCount)} onPress={() => open('/conversations/archived')} />
            </View>
          ) : undefined
        }
        extraData={[online, openId]}
        renderItem={({ item }) => (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={[namedWithBot(item.title, item.counterpart), isOnline(item) && onlineText, item.partnerRoom && t.partnerRoom, item.unreadCount > 0 && t.unreadCount(item.unreadCount), summary(item), formatTime(item.lastActivityAtUtc)].filter(Boolean).join(', ')}
            accessibilityState={{ selected: item.id === openId }}
            onPress={() => item.id !== openId && open({ pathname: '/conversations/[id]', params: { id: item.id, title: item.title } })}
            style={({ pressed }) => ({
              flexDirection: 'row',
              alignItems: 'center',
              gap: 12,
              paddingHorizontal: 16,
              paddingVertical: 10,
              borderBottomWidth: 1,
              borderBottomColor: palette.border,
              backgroundColor: item.id === openId ? palette.mine : pressed ? palette.surface : palette.bg,
            })}
          >
            <ConversationFace conversation={item} size={44} online={isOnline(item)} />
            <View style={{ flex: 1, minWidth: 0 }}>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text, fontSize: 16, fontWeight: item.unreadCount > 0 ? '700' : '500' }}>
                  {namedWithBot(item.title, item.counterpart)}
                  {item.partnerRoom && <Text style={{ color: palette.primary, fontSize: 12, fontWeight: '600' }}>{`  ${t.partnerRoom}`}</Text>}
                </Text>
                <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.lastActivityAtUtc)}</Text>
              </View>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 2 }}>
                <Text numberOfLines={1} style={{ flex: 1, color: palette.muted }}>
                  {unsent(item.id) > 0 ? (
                    <Text style={{ color: palette.danger }}>{t.unsentCount(unsent(item.id))}</Text>
                  ) : drafts.has(item.id) ? (
                    <>
                      <Text style={{ color: palette.danger, fontWeight: '600' }}>{t.draft}: </Text>
                      {drafts.get(item.id)!.replace(/\s+/g, ' ')}
                    </>
                  ) : (
                    lastText(item)
                  )}
                </Text>
                {item.unreadCount > 0 && (
                  <View style={{ minWidth: 22, paddingHorizontal: 6, borderRadius: 11, backgroundColor: palette.primary, alignItems: 'center' }}>
                    <Text style={{ color: palette.onPrimary, fontSize: 12, fontWeight: '700' }}>{item.unreadCount}</Text>
                  </View>
                )}
              </View>
            </View>
          </Pressable>
        )}
      />
      {!archive && (items?.length ?? 0) > 0 && (
          <Pressable
            accessibilityRole="button"
            onPress={() => open('/contacts')}
            style={({ pressed }) => ({
              position: 'absolute',
              right: 16,
              bottom: 16,
              paddingHorizontal: 20,
              paddingVertical: 14,
              borderRadius: 26,
              backgroundColor: palette.primary,
              opacity: pressed ? 0.85 : 1,
              elevation: 4,
            })}
          >
            <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{t.newChat}</Text>
          </Pressable>
      )}
      </View>
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}

/** A button beside the search field, with a count when something waits there. */
function CountButton({ title, count, onPress }: { title: string; count: number; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={count > 0 ? `${title}, ${count}` : title}
      onPress={onPress}
      style={{ flexGrow: 1, minHeight: 44, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, paddingHorizontal: 10, paddingVertical: 9, borderRadius: 10, borderWidth: 1, borderColor: palette.border }}
    >
      <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.primary, fontWeight: '600' }}>
        {title}
      </Text>
      {count > 0 && (
        <View style={{ minWidth: 20, paddingHorizontal: 5, borderRadius: 10, backgroundColor: palette.primary, alignItems: 'center' }}>
          <Text style={{ color: palette.onPrimary, fontSize: 12, fontWeight: '700' }}>{count}</Text>
        </View>
      )}
    </Pressable>
  );
}
