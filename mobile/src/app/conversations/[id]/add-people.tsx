import { Redirect, router, Stack, useLocalSearchParams } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { KeyboardAvoidingView, Platform, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { UserSummary } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { PeoplePicker, toggled } from '@/chat/PeoplePicker';
import { CopyrightNotice, ErrorText, PrimaryButton } from '@/components';
import { errorText, groupText } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Adds people to a group or channel (Phase 136). They see what is written from now on. */
export default function AddPeopleScreen() {
  const { id } = useLocalSearchParams<{ id: string }>();
  const { api, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [channel, setChannel] = useState(false);
  const [people, setPeople] = useState<UserSummary[] | null>(null);
  const [inside, setInside] = useState<ReadonlySet<string>>(new Set());
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const working = useRef(false);

  useEffect(() => {
    if (!api) return;
    let current = true;
    const load = async () => {
      const { conversation, participants } = await knockTwice.detail(api, id);
      const isChannel = conversation.type === 'channel';
      const list =
        isChannel && conversation.organizationId && conversation.workspaceId
          ? await knockTwice.workspaceMembers(api, conversation.organizationId, conversation.workspaceId)
          : conversation.organizationId
            ? await knockTwice.organizationMembers(api, conversation.organizationId)
            : await knockTwice.contacts(api);
      if (!current) return;
      setChannel(isChannel);
      setInside(new Set(participants.map((p) => p.user.id)));
      setPeople(list.map((x) => x.user));
    };
    load().catch((err) => {
      if (!current) return;
      setPeople([]);
      setError(errorText(err));
    });
    return () => {
      current = false;
    };
  }, [api, id]);

  if (!user) return <Redirect href="/" />;

  const add = async () => {
    if (!api || working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    try {
      await (channel ? knockTwice.addChannelMembers(api, id, [...selected]) : knockTwice.addParticipants(api, id, [...selected]));
      router.back();
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
      working.current = false;
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: groupText('addPeople') }} />
      <PeoplePicker people={people} inside={inside} selected={selected} onToggle={(userId) => setSelected((current) => toggled(current, userId))} />
      <View style={{ padding: 12, paddingBottom: insets.bottom + 4, gap: 8, borderTopWidth: 1, borderTopColor: palette.border }}>
        {error && <ErrorText>{error}</ErrorText>}
        <PrimaryButton title={groupText('addPeople')} busy={busy} disabled={selected.size === 0} onPress={() => void add()} />
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
    </KeyboardAvoidingView>
  );
}
