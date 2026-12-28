import { Redirect, router, Stack, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Alert, KeyboardAvoidingView, Modal, Platform, Pressable, ScrollView, Text, View } from 'react-native';
import { SafeAreaView, useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ChannelDetailResponse, ConversationDetailResponse, NotificationLevel, ParticipantRole } from '@contracts';
import { ApiError } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { afterSheetMs } from '@/chat/useAfterSheet';
import { CopyrightNotice, ErrorText, Field, LinkButton, OutlineButton, PrimaryButton } from '@/components';
import { ConversationFace, Face, useOnline } from '@/Face';
import { memberActions, placeOf, type Member } from '@/groups';
import { archiveChannelText, channelText, channelVisibility, confirmText, countText, errorText, groupText, levelTexts, onlineText, privateTexts, roleText, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

const levels: NotificationLevel[] = ['all', 'mentions', 'nothing'];

/**
 * About a conversation (Phase 136): what notifies you, your archive, and for groups and channels who
 * takes part. Owners, administrators and channel managers add, remove and promote people here, with
 * the web's rules; a channel's own settings, teams and guest invitations stay on the web.
 */
export default function DetailsScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const { api, realtime, user, copy, brandingRemoved } = useSession();
  const palette = usePalette();
  const online = useOnline();
  const insets = useSafeAreaInsets();
  const [detail, setDetail] = useState<ConversationDetailResponse | null>(null);
  const [channel, setChannel] = useState<ChannelDetailResponse | null>(null);
  const [editing, setEditing] = useState<{ title: string; description: string } | null>(null);
  const [menu, setMenu] = useState<Member | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const working = useRef(false);
  const gone = useRef(false);

  /** Back to the list: you left, archived it, or were removed. */
  const close = useCallback(() => {
    if (gone.current) return;
    gone.current = true;
    router.dismissTo('/conversations');
  }, []);

  const load = useCallback(async () => {
    if (!api || gone.current) return;
    try {
      const next = await knockTwice.detail(api, id);
      setChannel(next.conversation.type === 'channel' ? await knockTwice.channel(api, id).catch(() => null) : null);
      setDetail(next);
      setError(null);
    } catch (err) {
      if (gone.current) return;
      if (err instanceof ApiError && (err.status === 403 || err.status === 404)) {
        copy.removeChat(id);
        close();
        return;
      }
      setError(errorText(err));
    }
  }, [api, close, copy, id]);

  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  useEffect(() => {
    if (!realtime) return;
    const offs = [
      realtime.onConversationUpdated((event) => {
        if (event.conversationId === id && event.change !== 'read') void load();
      }),
      realtime.onReconnected(() => void load()),
    ];
    return () => offs.forEach((off) => off());
  }, [realtime, id, load]);

  if (!user) return <Redirect href="/" />;

  /** One change at a time; what is shown afterwards is the server's answer. */
  const act = async (action: () => Promise<unknown>, then?: () => void) => {
    if (!api || working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    try {
      await action();
      if (then) then();
      else await load();
    } catch (err) {
      await load();
      setError(errorText(err));
    } finally {
      working.current = false;
      setBusy(false);
    }
  };

  const title = groupText('details');
  if (!detail) {
    return (
      <View style={{ flex: 1 }}>
        <Stack.Screen options={{ title }} />
        <ConnectionBanner />
        <View style={{ flex: 1, padding: 16 }}>{error ? <ErrorText>{error}</ErrorText> : <Text style={{ color: palette.muted }}>{t.loading}</Text>}</View>
        <SafeAreaView edges={['bottom']}>
          <CopyrightNotice hidden={brandingRemoved} />
        </SafeAreaView>
      </View>
    );
  }

  const c = detail.conversation;
  const here = !!c.counterpart && online.has(c.counterpart.id);
  const place = placeOf(detail, channel);
  const shared = place.kind !== 'other';
  const level = c.notificationLevel ?? (c.muted ? 'mentions' : 'all');
  const about =
    place.kind === 'channel'
      ? [c.partnerRoom ? channelText('partnerRoom') : c.visibility && channelVisibility[c.visibility], c.organizationName, channel?.channel.workspaceName]
      : place.kind === 'group'
        ? [c.organizationName ?? groupText('personal')]
        : [c.organizationName];
  const host = place.members.find((m) => m.host);
  const description = channel?.channel.description ?? detail.description;

  const leave = () => {
    const text = confirmText(place.kind === 'channel' ? 'leaveChannel' : 'leaveConversation', c.title);
    Alert.alert(text.title, text.text, [
      { text: t.cancel, style: 'cancel' },
      {
        text: text.action,
        style: 'destructive',
        onPress: () =>
          void act(
            () => (place.kind === 'channel' ? knockTwice.leaveChannel(api!, id) : knockTwice.leaveGroup(api!, id)),
            () => {
              copy.removeChat(id);
              close();
            },
          ),
      },
    ]);
  };

  const setRole = (member: Member, role: Member['role']) =>
    act(() =>
      place.kind === 'channel'
        ? knockTwice.setChannelManager(api!, id, member.user.id, role === 'manager')
        : knockTwice.setParticipantRole(api!, id, member.user.id, role as ParticipantRole),
    );
  const remove = (member: Member) => {
    const run = () => void act(() => (place.kind === 'channel' ? knockTwice.removeChannelMember(api!, id, member.user.id) : knockTwice.removeParticipant(api!, id, member.user.id)));
    if (member.role !== 'guest') return run();
    const text = confirmText('removeRoomGuest', member.user.displayName);
    Alert.alert(text.title, text.text, [
      { text: t.cancel, style: 'cancel' },
      { text: text.action, style: 'destructive', onPress: run },
    ]);
  };

  const heading = { color: palette.text, fontWeight: '700', fontSize: 16 } as const;
  const muted = { color: palette.muted } as const;
  const chosen = menu && memberActions(place, menu, user.id);

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title }} />
      <ConnectionBanner />
      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 20 }}>
        {editing ? (
          <View style={{ gap: 10 }}>
            <Field label={groupText('groupName')} value={editing.title} maxLength={100} onChangeText={(value) => setEditing({ ...editing, title: value })} />
            <Field label={groupText('description')} value={editing.description} maxLength={500} multiline onChangeText={(value) => setEditing({ ...editing, description: value })} />
            <PrimaryButton
              title={t.save}
              busy={busy}
              disabled={!editing.title.trim()}
              onPress={() =>
                void act(async () => {
                  await knockTwice.updateGroup(api!, id, { title: editing.title.trim(), description: editing.description.trim() });
                  setEditing(null);
                })
              }
            />
            <LinkButton title={t.cancel} onPress={() => setEditing(null)} />
          </View>
        ) : (
          <View style={{ gap: 4 }}>
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 14 }}>
              <ConversationFace conversation={c} size={64} online={here} />
              <View style={{ flex: 1 }}>
                <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 20, fontWeight: '700' }}>
                  {c.title}
                </Text>
                {here && <Text style={muted}>{onlineText}</Text>}
              </View>
            </View>
            {about.some(Boolean) && <Text style={muted}>{about.filter(Boolean).join(' · ')}</Text>}
            {host && <Text style={muted}>{channelText('hostedBy', { name: host.user.displayName })}</Text>}
            {c.archivedAtUtc && <Text style={muted}>{channelText('archivedNotice')}</Text>}
            {!!description && <Text style={{ color: palette.text, marginTop: 4 }}>{description}</Text>}
            {place.kind === 'group' && place.canManage && (
              <View style={{ alignItems: 'flex-start' }}>
                <LinkButton title={t.editGroup} onPress={() => setEditing({ title: c.title, description: detail.description ?? '' })} />
              </View>
            )}
          </View>
        )}
        {error && <ErrorText>{error}</ErrorText>}

        <View accessibilityRole="radiogroup" accessibilityLabel={levelTexts.label} style={{ gap: 2 }}>
          <Text accessibilityRole="header" style={heading}>
            {levelTexts.label}
          </Text>
          {levels.map((option) => (
            <Pressable
              key={option}
              accessibilityRole="radio"
              accessibilityState={{ checked: level === option, disabled: busy }}
              disabled={busy}
              onPress={() => {
                if (level !== option) void act(() => knockTwice.setNotificationLevel(api!, id, option));
              }}
              style={{ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 44 }}
            >
              <View style={{ width: 22, height: 22, borderRadius: 11, borderWidth: 2, borderColor: level === option ? palette.primary : palette.border, alignItems: 'center', justifyContent: 'center' }}>
                {level === option && <View style={{ width: 12, height: 12, borderRadius: 6, backgroundColor: palette.primary }} />}
              </View>
              <Text style={{ color: palette.text, fontSize: 16 }}>{levelTexts[option]}</Text>
            </Pressable>
          ))}
        </View>

        {shared && (
          <View style={{ gap: 4 }}>
            <Text accessibilityRole="header" style={heading}>
              {countText(place.kind === 'channel' ? 'members' : 'participants', place.members.length)}
            </Text>
            {c.myRole === 'guest' && <Text style={muted}>{channelText('guestNotice')}</Text>}
            {place.canManage && !c.archivedAtUtc && (
              <View style={{ marginVertical: 6 }}>
                <OutlineButton title={groupText('addPeople')} onPress={() => router.push({ pathname: '/conversations/[id]/add-people', params: { id } })} />
              </View>
            )}
            {place.members.map((member) => {
              const actions = memberActions(place, member, user.id);
              return (
                <View key={member.user.id} style={{ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 52, borderBottomWidth: 1, borderBottomColor: palette.border }}>
                  <Face user={member.user} online={online.has(member.user.id)} />
                  <View style={{ flex: 1, minWidth: 0 }}>
                    <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16 }}>
                      {member.user.displayName}
                    </Text>
                    <Text style={{ color: palette.muted, fontSize: 13 }}>{[roleText(member.role), online.has(member.user.id) && onlineText, member.host && channelText('host')].filter(Boolean).join(' · ')}</Text>
                  </View>
                  {(actions.remove || actions.roles.length > 0) && (
                    <Pressable
                      accessibilityRole="button"
                      accessibilityLabel={t.moreNamed(member.user.displayName)}
                      disabled={busy}
                      onPress={() => setMenu(member)}
                      style={{ minWidth: 44, minHeight: 44, alignItems: 'center', justifyContent: 'center' }}
                    >
                      <Text style={{ color: palette.muted, fontSize: 20, fontWeight: '700' }}>⋮</Text>
                    </Pressable>
                  )}
                </View>
              );
            })}
          </View>
        )}

        <View style={{ gap: 10 }}>
          {c.type === 'website' && c.organizationId && (
            <OutlineButton title={t.supportOpenCase} onPress={() => router.push({ pathname: '/support/[id]', params: { id, org: c.organizationId! } })} />
          )}
          {c.type === 'direct' && c.counterpart && !c.counterpart.deleted && (
            <OutlineButton
              title={privateTexts.menuItem}
              onPress={() => router.push({ pathname: '/private/new', params: { userId: c.counterpart!.id, name: c.counterpart!.displayName, ...(c.organizationId ? { org: c.organizationId } : {}) } })}
            />
          )}
          {c.type !== 'website' && (
            <OutlineButton
              title={c.personallyArchived ? t.archiveRestore : place.kind === 'channel' ? archiveChannelText : t.archiveAdd}
              disabled={busy}
              onPress={() => void act(() => knockTwice.setArchived(api!, id, !c.personallyArchived), close)}
            />
          )}
          {shared && (
            <Pressable accessibilityRole="button" disabled={busy} onPress={leave} style={{ minHeight: 44, alignItems: 'center', justifyContent: 'center' }}>
              <Text style={{ color: palette.danger, fontWeight: '600', fontSize: 16 }}>{place.kind === 'channel' ? channelText('leaveChannel') : groupText('leave')}</Text>
            </Pressable>
          )}
        </View>
      </ScrollView>
      <Modal visible={!!menu} transparent animationType="slide" onRequestClose={() => setMenu(null)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(null)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        {menu && chosen && (
          <View style={{ backgroundColor: palette.bg, padding: 12, paddingBottom: insets.bottom + 12, gap: 4 }}>
            <Text accessibilityRole="header" numberOfLines={1} style={{ color: palette.text, fontWeight: '700', fontSize: 16, padding: 8 }}>
              {menu.user.displayName}
            </Text>
            {chosen.roles.map((role) => (
              <LinkButton
                key={role}
                title={t.makeRole[role] ?? role}
                onPress={() => {
                  setMenu(null);
                  void setRole(menu, role);
                }}
              />
            ))}
            {chosen.remove && (
              <LinkButton
                title={groupText('remove')}
                onPress={() => {
                  setMenu(null);
                  setTimeout(() => remove(menu), afterSheetMs);
                }}
              />
            )}
            <LinkButton title={t.cancel} onPress={() => setMenu(null)} />
          </View>
        )}
      </Modal>
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}
