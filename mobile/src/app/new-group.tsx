import { Redirect, router, Stack } from 'expo-router';
import { useEffect, useMemo, useRef, useState } from 'react';
import { KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { OrganizationResponse, UserSummary } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { PeoplePicker, toggled } from '@/chat/PeoplePicker';
import { Choices, CopyrightNotice, ErrorText, Field, PrimaryButton } from '@/components';
import { errorText, groupText, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

const none: ReadonlySet<string> = new Set();

/** A new group (Phase 136): personal, with your contacts, or inside an organization, with its members. */
export default function NewGroupScreen() {
  const { api, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [organizations, setOrganizations] = useState<OrganizationResponse[]>([]);
  /** An organization's id, or empty for a personal group. */
  const [place, setPlace] = useState('');
  const [people, setPeople] = useState<UserSummary[] | null>(null);
  const [title, setTitle] = useState('');
  const [selected, setSelected] = useState(none);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const working = useRef(false);
  const meId = user?.id;
  const inside = useMemo(() => new Set(meId ? [meId] : []), [meId]);

  useEffect(() => {
    if (api) knockTwice.organizations(api).then(setOrganizations, () => undefined);
  }, [api]);

  useEffect(() => {
    if (!api) return;
    let current = true;
    setPeople(null);
    setSelected(none);
    setError(null);
    (place ? knockTwice.organizationMembers(api, place) : knockTwice.contacts(api)).then(
      (list) => {
        if (current) setPeople(list.map((x) => x.user));
      },
      (err) => {
        if (!current) return;
        setPeople([]);
        setError(errorText(err));
      },
    );
    return () => {
      current = false;
    };
  }, [api, place]);

  if (!user) return <Redirect href="/" />;

  const create = async () => {
    if (!api || working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    try {
      const group = await knockTwice.createGroup(api, title.trim(), [...selected], place || null);
      router.replace({ pathname: '/conversations/[id]', params: { id: group.id, title: group.title } });
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
      working.current = false;
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.newGroup }} />
      <PeoplePicker
        people={people}
        inside={inside}
        selected={selected}
        onToggle={(id) => setSelected((current) => toggled(current, id))}
        header={
          <>
            <Field label={groupText('groupName')} value={title} onChangeText={setTitle} maxLength={100} />
            {organizations.length > 0 && (
              <Choices label={groupText('scope')} items={[{ id: '', name: groupText('personal') }, ...organizations]} value={place} onChange={setPlace} />
            )}
            <Text style={{ color: palette.muted, fontSize: 12 }}>{groupText(place ? 'scopeOrganizationHint' : 'scopePersonalHint')}</Text>
          </>
        }
      />
      <View style={{ padding: 12, paddingBottom: insets.bottom + 4, gap: 8, borderTopWidth: 1, borderTopColor: palette.border }}>
        {error && <ErrorText>{error}</ErrorText>}
        <PrimaryButton title={groupText('createGroup')} busy={busy} disabled={!title.trim() || selected.size === 0} onPress={() => void create()} />
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
    </KeyboardAvoidingView>
  );
}
