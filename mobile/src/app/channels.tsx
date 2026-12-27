import { Redirect, router, Stack, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Pressable, RefreshControl, SectionList, Text, TextInput, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { ChannelResponse, OrganizationResponse, WorkspaceResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { Choices, CopyrightNotice, ErrorText, SmallButton } from '@/components';
import { channelLists, startPlace } from '@/groups';
import { channelLists as listTitles, channelText, channelVisibility, countText, emptyChannels, errorText, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** The channels of your workspaces (Phase 136): open those you are in, and join the public ones. */
export default function ChannelsScreen() {
  const { api, realtime, user, copy, brandingRemoved } = useSession();
  const palette = usePalette();
  const [organizations, setOrganizations] = useState<OrganizationResponse[] | null>(null);
  const [organizationId, setOrganizationId] = useState('');
  const [workspaces, setWorkspaces] = useState<WorkspaceResponse[]>([]);
  const [workspaceId, setWorkspaceId] = useState('');
  const [channels, setChannels] = useState<ChannelResponse[] | null>(null);
  const [query, setQuery] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const working = useRef(false);
  const request = useRef(0);
  /** The workspace to open first in the organization chosen for you. */
  const start = useRef<string | null>(null);

  const loadOrganizations = useCallback(async () => {
    if (!api) return;
    try {
      const list = await knockTwice.organizations(api);
      setOrganizations(list);
      setError(null);
      setOrganizationId((current) => {
        if (list.some((o) => o.id === current)) return current;
        const place = startPlace(copy.list() ?? [], list);
        start.current = place?.workspaceId ?? null;
        return place?.organizationId ?? '';
      });
    } catch (err) {
      setError(errorText(err));
    }
  }, [api, copy]);
  useEffect(() => void loadOrganizations(), [loadOrganizations]);

  useEffect(() => {
    if (!api || !organizationId) return;
    let current = true;
    setWorkspaces([]);
    setWorkspaceId('');
    setChannels(null);
    knockTwice.workspaces(api, organizationId).then(
      (list) => {
        if (!current) return;
        const wanted = list.find((w) => w.id === start.current) ?? list.find((w) => w.myRole) ?? list[0];
        start.current = null;
        setWorkspaces(list);
        setWorkspaceId(wanted?.id ?? '');
        if (!wanted) setChannels([]);
      },
      (err) => {
        if (current) setError(errorText(err));
      },
    );
    return () => {
      current = false;
    };
  }, [api, organizationId]);

  const load = useCallback(async () => {
    if (!api || !organizationId || !workspaceId) return;
    const mine = ++request.current;
    try {
      const list = await knockTwice.channels(api, organizationId, workspaceId);
      if (mine !== request.current) return;
      setChannels(list);
      setError(null);
    } catch (err) {
      if (mine === request.current) setError(errorText(err));
    }
  }, [api, organizationId, workspaceId]);

  // On choosing a workspace, and on coming back from a channel.
  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );
  const loadAll = useCallback(() => Promise.all([loadOrganizations(), load()]), [loadOrganizations, load]);
  useEffect(() => realtime?.onReconnected(() => void loadAll()), [realtime, loadAll]);

  const lists = useMemo(() => channelLists(channels ?? [], query), [channels, query]);
  if (!user) return <Redirect href="/" />;

  const open = (channel: ChannelResponse) => router.push({ pathname: '/conversations/[id]', params: { id: channel.id, title: channel.name } });
  const join = async (channel: ChannelResponse) => {
    if (!api || working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    try {
      await knockTwice.joinChannel(api, channel.id);
      open(channel);
    } catch (err) {
      await load();
      setError(errorText(err));
    } finally {
      working.current = false;
      setBusy(false);
    }
  };

  const sections = [
    { title: listTitles.discover, data: lists.discover },
    { title: listTitles.joined, data: lists.joined },
    { title: listTitles.archived, data: lists.archived },
  ].filter((s) => s.data.length > 0);
  const empty =
    organizations?.length === 0 ? channelText('noOrganization') : channels === null ? (error ? '' : t.loading) : channels.length === 0 ? emptyChannels : channelText('noMatches');

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen options={{ title: channelText('title') }} />
      <ConnectionBanner />
      {!!organizations?.length && (
        <View style={{ padding: 12, gap: 10, borderBottomWidth: 1, borderBottomColor: palette.border }}>
          {organizations.length > 1 && <Choices label={channelText('organization')} items={organizations} value={organizationId} onChange={setOrganizationId} />}
          {workspaces.length > 1 && (
            <Choices
              label={channelText('workspace')}
              items={workspaces}
              value={workspaceId}
              onChange={(next) => {
                setChannels(null);
                setWorkspaceId(next);
              }}
            />
          )}
          <TextInput
            accessibilityLabel={channelText('findPlaceholder')}
            placeholder={channelText('findPlaceholder')}
            placeholderTextColor={palette.muted}
            value={query}
            onChangeText={setQuery}
            autoCapitalize="none"
            autoCorrect={false}
            style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
          />
        </View>
      )}
      {error && (
        <View style={{ padding: 12 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      <SectionList
        sections={sections}
        keyExtractor={(c) => c.id}
        keyboardShouldPersistTaps="handled"
        stickySectionHeadersEnabled={false}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void loadAll().finally(() => setRefreshing(false));
            }}
          />
        }
        ListEmptyComponent={<Text style={{ color: palette.muted, padding: 16 }}>{empty}</Text>}
        ListFooterComponent={sections.length > 0 ? <Text style={{ color: palette.muted, fontSize: 12, padding: 16 }}>{channelText('privacyNote')}</Text> : undefined}
        renderSectionHeader={({ section }) => (
          <Text accessibilityRole="header" style={{ color: palette.muted, fontWeight: '700', paddingHorizontal: 16, paddingTop: 16, paddingBottom: 4 }}>
            {section.title}
          </Text>
        )}
        renderItem={({ item }) => {
          const about = (
            <>
              <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16, fontWeight: '500' }}>
                {`# ${item.name}`}
              </Text>
              {!!item.description && (
                <Text numberOfLines={2} style={{ color: palette.muted }}>
                  {item.description}
                </Text>
              )}
              <Text style={{ color: palette.muted, fontSize: 12 }}>
                {[item.partnerRoom ? channelText('partnerRoom') : item.visibility === 'private' && channelVisibility.private, countText('members', item.memberCount)].filter(Boolean).join(' · ')}
              </Text>
            </>
          );
          return (
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12, paddingHorizontal: 16, borderBottomWidth: 1, borderBottomColor: palette.border }}>
              {item.joined ? (
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={channelText('openNamed', { name: item.name })}
                  onPress={() => open(item)}
                  style={({ pressed }) => ({ flex: 1, minWidth: 0, gap: 2, paddingVertical: 12, opacity: pressed ? 0.6 : 1 })}
                >
                  {about}
                </Pressable>
              ) : (
                <View style={{ flex: 1, minWidth: 0, gap: 2, paddingVertical: 12 }}>{about}</View>
              )}
              {!item.joined && !item.archivedAtUtc && (
                <SmallButton primary disabled={busy} title={channelText('join')} label={channelText('joinNamed', { name: item.name })} onPress={() => void join(item)} />
              )}
            </View>
          );
        }}
      />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
