import { Redirect, router, Stack, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { RefreshControl, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { MyGuestInvitationResponse, MyInvitationResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, NoticeText, SmallButton } from '@/components';
import { channelText, contactText, errorText, invitedAs, organizationInvitationText, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Invitations addressed to you (Phase 136): to an organization, or as a guest to one of its rooms. */
export default function InvitationsScreen() {
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const [toOrganizations, setToOrganizations] = useState<MyInvitationResponse[] | null>(null);
  const [toRooms, setToRooms] = useState<MyGuestInvitationResponse[]>([]);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const working = useRef(false);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const [organizations, rooms] = await Promise.all([knockTwice.invitations(api), knockTwice.guestInvitations(api)]);
      setToOrganizations(organizations);
      setToRooms(rooms);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);

  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );
  useEffect(() => {
    if (!realtime) return;
    const offs = [realtime.onInvitationsChanged(() => void load()), realtime.onReconnected(() => void load())];
    return () => offs.forEach((off) => off());
  }, [realtime, load]);

  if (!user) return <Redirect href="/" />;

  const act = async (action: () => Promise<string | null>) => {
    if (!api || working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      setNotice(await action());
      await load();
    } catch (err) {
      // It may have been withdrawn meanwhile: show how it is now.
      await load();
      setError(errorText(err));
    } finally {
      working.current = false;
      setBusy(false);
    }
  };

  const card = (id: string, name: string, title: string, about: string, accept: () => Promise<string | null>, decline: () => Promise<unknown>) => (
    <View key={id} style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 12, padding: 14, gap: 6 }}>
      <Text style={{ color: palette.text, fontSize: 16, fontWeight: '600' }}>{title}</Text>
      <Text style={{ color: palette.muted }}>{about}</Text>
      <View style={{ flexDirection: 'row', gap: 10, marginTop: 6 }}>
        <SmallButton primary disabled={busy} title={contactText('accept')} label={t.acceptInvitationTo(name)} onPress={() => void act(accept)} />
        <SmallButton
          disabled={busy}
          title={contactText('decline')}
          label={t.declineInvitationTo(name)}
          onPress={() =>
            void act(async () => {
              await decline();
              return null;
            })
          }
        />
      </View>
    </View>
  );
  const count = (toOrganizations?.length ?? 0) + toRooms.length;

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.invitations }} />
      <ConnectionBanner />
      <NoticeText>{notice}</NoticeText>
      <ScrollView
        contentContainerStyle={{ padding: 16, gap: 12 }}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void load().finally(() => setRefreshing(false));
            }}
          />
        }
      >
        {error && <ErrorText>{error}</ErrorText>}
        {count === 0 && !error && <Text style={{ color: palette.muted }}>{toOrganizations === null ? t.loading : t.invitationsEmpty}</Text>}
        {toOrganizations?.map((i) =>
          card(
            i.id,
            i.organizationName,
            organizationInvitationText(i.invitedBy?.displayName, i.organizationName),
            invitedAs(i.role),
            async () => {
              await knockTwice.acceptInvitation(api!, i.id);
              return t.joinedOrganization(i.organizationName);
            },
            () => knockTwice.declineInvitation(api!, i.id),
          ),
        )}
        {toRooms.map((i) =>
          card(
            i.id,
            `#${i.channelName}`,
            channelText('guestInvitation', { name: i.invitedBy?.displayName ?? t.someone, channel: i.channelName, organization: i.organizationName }),
            channelText('guestHint'),
            async () => {
              const id = await knockTwice.acceptGuestInvitation(api!, i.id);
              router.push({ pathname: '/conversations/[id]', params: { id, title: i.channelName } });
              return null;
            },
            () => knockTwice.declineGuestInvitation(api!, i.id),
          ),
        )}
      </ScrollView>
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
