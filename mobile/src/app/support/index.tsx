import { Redirect, router, Stack, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { FlatList, Pressable, RefreshControl, Text, TextInput, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { OrganizationResponse, SupportInboxItemResponse, SupportInboxPageResponse } from '@contracts';
import { toPlainText } from '@shared/messageFormat';
import { knockTwice, type SupportAgentResponse, type SupportAvailability } from '@/api/knockTwice';
import { Choices, CopyrightNotice, ErrorText, LinkButton, SmallButton } from '@/components';
import { Face } from '@/Face';
import { agoText, channelText, errorText, fill, support, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { customerFace, queueFilter, supportOrganizations, supportQueues, type SupportQueue } from '@/support';
import { CaseChips } from '@/support/CaseChips';
import { usePalette } from '@/theme';

const pageSize = 20;
/** Visitors' messages are announced only to people taking part, so the list is read again now and then. */
const refreshMs = 30_000;

const names: Record<SupportQueue, string> = { mine: support.desktop.mine, waiting: support.desktop.waiting, pending: support.desktop.pending, closed: support.tabs.closed };
const empty: Record<SupportQueue, string> = { mine: support.desktop.noAssigned, waiting: t.supportNobodyWaits, pending: support.empty.pending, closed: support.empty.closed };

/** The support inbox (Phase 141): your availability, your cases, and those waiting for somebody to take them. */
export default function SupportScreen() {
  const { org } = useLocalSearchParams<{ org?: string }>();
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const [organizations, setOrganizations] = useState<OrganizationResponse[] | null>(null);
  const [organizationId, setOrganizationId] = useState('');
  const [queue, setQueue] = useState<SupportQueue>('mine');
  const [search, setSearch] = useState('');
  const [applied, setApplied] = useState('');
  const [take, setTake] = useState(pageSize);
  const [page, setPage] = useState<SupportInboxPageResponse | null>(null);
  const [counts, setCounts] = useState<Partial<Record<SupportQueue, number>>>({});
  const [me, setMe] = useState<SupportAgentResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  /** Apart from the other, which stays when the list is read again. */
  const [loadError, setLoadError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [claiming, setClaiming] = useState(false);
  const request = useRef(0);
  const userId = user?.id;

  useEffect(() => {
    if (!api) return;
    let current = true;
    void (async () => {
      try {
        const list = supportOrganizations(await knockTwice.organizations(api));
        let chosen = list.find((o) => o.id === org) ?? list[0];
        // Without a choice, the first one whose inbox has anything.
        if (!org && list.length > 1) {
          for (const organization of list) {
            const inbox = await knockTwice.supportInbox(api, organization.id, { status: 'all', take: 1 }).catch(() => null);
            if (!inbox?.counts.all) continue;
            chosen = organization;
            break;
          }
        }
        if (!current) return;
        setOrganizations(list);
        setOrganizationId(chosen?.id ?? '');
      } catch (err) {
        if (current) setLoadError(errorText(err));
      }
    })();
    return () => {
      current = false;
    };
  }, [api, org]);

  // While typing, the list follows shortly after.
  useEffect(() => {
    const timer = setTimeout(() => setApplied(search.trim()), 300);
    return () => clearTimeout(timer);
  }, [search]);

  const load = useCallback(async () => {
    if (!api || !organizationId) return;
    const mine = ++request.current;
    try {
      const [inbox, own, all, agents] = await Promise.all([
        knockTwice.supportInbox(api, organizationId, queueFilter(queue, applied, take)),
        knockTwice.supportInbox(api, organizationId, queueFilter('mine', '', 1)),
        knockTwice.supportInbox(api, organizationId, { status: 'all', take: 1 }),
        knockTwice.supportAgents(api, organizationId).catch(() => null),
      ]);
      if (mine !== request.current) return;
      setPage(inbox);
      setCounts({ mine: own.total, waiting: all.counts.unassignedOpen ?? 0, pending: all.counts.pending });
      if (agents) setMe(agents.find((a) => a.user.id === userId) ?? null);
      setLoadError(null);
    } catch (err) {
      if (mine === request.current) setLoadError(errorText(err));
    }
  }, [api, organizationId, queue, applied, take, userId]);

  // On opening, on coming back from a case, and every half a minute while the list is open.
  useFocusEffect(
    useCallback(() => {
      void load();
      const timer = setInterval(() => void load(), refreshMs);
      return () => clearInterval(timer);
    }, [load]),
  );

  useEffect(() => {
    if (!realtime) return;
    // One change is often announced more than once.
    let timer: ReturnType<typeof setTimeout> | null = null;
    const soon = () => {
      timer ??= setTimeout(() => {
        timer = null;
        void load();
      }, 300);
    };
    const offs = [realtime.onConversationUpdated(soon), realtime.onMessage(soon), realtime.onReconnected(soon)];
    return () => {
      offs.forEach((off) => off());
      if (timer) clearTimeout(timer);
    };
  }, [realtime, load]);

  if (!user) return <Redirect href="/" />;

  const open = (id: string) => router.push({ pathname: '/support/[id]', params: { id, org: organizationId } });
  const choose = (next: SupportQueue) => {
    if (next === queue) return;
    setError(null);
    setPage(null);
    setTake(pageSize);
    setQueue(next);
  };
  const claim = async (id: string) => {
    if (!api || claiming) return;
    setClaiming(true);
    setError(null);
    try {
      await knockTwice.claimCase(api, id);
      open(id);
    } catch (err) {
      await load();
      setError(errorText(err));
    } finally {
      setClaiming(false);
    }
  };
  const setAvailability = async (availability: SupportAvailability) => {
    if (!api || !me || me.availability === availability) return;
    const before = me;
    setMe({ ...me, availability });
    setError(null);
    try {
      await knockTwice.setAvailability(api, organizationId, availability);
      void load();
    } catch (err) {
      setMe(before);
      setError(errorText(err));
    }
  };

  const items = page?.items ?? [];
  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen options={{ title: support.title }} />
      <ConnectionBanner />
      <FlatList
        data={items}
        keyExtractor={(item) => item.conversation.conversationId}
        keyboardShouldPersistTaps="handled"
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void load().finally(() => setRefreshing(false));
            }}
          />
        }
        ListHeaderComponent={
          organizations?.length ? (
            <View style={{ padding: 12, gap: 12, borderBottomWidth: 1, borderBottomColor: palette.border }}>
              {organizations.length > 1 && (
                <Choices
                  label={channelText('organization')}
                  items={organizations}
                  value={organizationId}
                  onChange={(next) => {
                    if (next === organizationId) return;
                    setPage(null);
                    setCounts({});
                    setMe(null);
                    setTake(pageSize);
                    setOrganizationId(next);
                  }}
                />
              )}
              {me && (
                <View style={{ gap: 6 }}>
                  <Text style={{ color: palette.muted, fontSize: 13 }}>{support.agents.yourStatus}</Text>
                  <Choices
                    label={support.agents.yourStatus}
                    items={(['available', 'away', 'offline'] as const).map((id) => ({ id, name: support.agents.availability[id] }))}
                    value={me.availability}
                    onChange={(next) => void setAvailability(next as SupportAvailability)}
                  />
                  {me.availability === 'available' && <Text style={{ color: palette.muted, fontSize: 12 }}>{t.supportAwayHint}</Text>}
                </View>
              )}
              <Choices
                label={support.desktop.queues}
                items={supportQueues.map((id) => ({ id, name: counts[id] ? `${names[id]} ${counts[id]}` : names[id] }))}
                value={queue}
                onChange={(next) => choose(next as SupportQueue)}
              />
              <TextInput
                accessibilityLabel={support.searchLabel}
                placeholder={support.searchPlaceholder}
                placeholderTextColor={palette.muted}
                value={search}
                onChangeText={setSearch}
                autoCapitalize="none"
                autoCorrect={false}
                style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
              />
              {(error ?? loadError) && <ErrorText>{error ?? loadError}</ErrorText>}
            </View>
          ) : loadError ? (
            <View style={{ padding: 12 }}>
              <ErrorText>{loadError}</ErrorText>
            </View>
          ) : undefined
        }
        ListEmptyComponent={
          <Text style={{ color: palette.muted, padding: 16 }}>
            {organizations?.length === 0 ? support.noAccess : page === null ? (loadError ? '' : t.loading) : applied ? support.noMatches : empty[queue]}
          </Text>
        }
        ListFooterComponent={
          page && items.length < page.total ? (
            <View style={{ alignItems: 'center', paddingVertical: 8 }}>
              <Text style={{ color: palette.muted, fontSize: 12 }}>{fill(support.showing, { shown: String(items.length), total: String(page.total) })}</Text>
              {take < 100 && <LinkButton title={support.loadMore} onPress={() => setTake((n) => Math.min(100, n + pageSize))} />}
            </View>
          ) : undefined
        }
        renderItem={({ item }) => <CaseRow item={item} userId={userId} busy={claiming} onOpen={open} onClaim={(id) => void claim(id)} />}
      />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}

function CaseRow({ item, userId, busy, onOpen, onClaim }: { item: SupportInboxItemResponse; userId?: string; busy: boolean; onOpen: (id: string) => void; onClaim: (id: string) => void }) {
  const palette = usePalette();
  const c = item.conversation;
  const unread = c.unreadCount > 0;
  const title = toPlainText(item.title ?? '');
  const last = item.lastMessage && toPlainText(item.lastMessage.text ?? '');
  const assignee = !c.assignedTo ? support.unassigned : c.assignedTo.id === userId ? support.assignedToYou : c.assignedTo.displayName;
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, paddingEnd: 12, borderBottomWidth: 1, borderBottomColor: palette.border }}>
      <Pressable
        accessibilityRole="button"
        onPress={() => onOpen(c.conversationId)}
        style={({ pressed }) => ({ flex: 1, minWidth: 0, flexDirection: 'row', gap: 12, paddingStart: 16, paddingVertical: 12, opacity: pressed ? 0.6 : 1 })}
      >
        <Face user={customerFace(c.conversationId, c.visitorName)} size={40} />
        <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
            <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text, fontSize: 16, fontWeight: unread ? '700' : '500' }}>
              {c.visitorName}
              {!!c.caseNumber && <Text style={{ color: palette.muted, fontSize: 13, fontWeight: '400' }}>{`  #${c.caseNumber}`}</Text>}
            </Text>
            <Text style={{ color: palette.muted, fontSize: 12 }}>{agoText(c.lastActivityAtUtc)}</Text>
          </View>
          <Text numberOfLines={1} style={{ color: palette.text }}>
            {title || support.untitled}
          </Text>
          {item.lastMessage && last !== title && (
            <Text numberOfLines={1} style={{ color: palette.muted }}>
              {last || t.fileOnly}
            </Text>
          )}
          <CaseChips case={c} />
          <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
            <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.muted, fontSize: 13 }}>
              {assignee}
            </Text>
            {unread && (
              <View accessibilityLabel={fill(c.unreadCount === 1 ? support.unread_one : support.unread_other, { count: String(c.unreadCount) })} style={{ minWidth: 20, paddingHorizontal: 5, borderRadius: 10, backgroundColor: palette.primary, alignItems: 'center' }}>
                <Text style={{ color: palette.onPrimary, fontSize: 12, fontWeight: '700' }}>{c.unreadCount}</Text>
              </View>
            )}
          </View>
        </View>
      </Pressable>
      {c.status === 'open' && !c.assignedTo && (
        <SmallButton primary disabled={busy} title={t.supportTake} label={fill(support.claimNamed, { name: c.visitorName })} onPress={() => onClaim(c.conversationId)} />
      )}
    </View>
  );
}
