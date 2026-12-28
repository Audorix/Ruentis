import { Redirect, router, Stack, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Modal, Pressable, RefreshControl, SectionList, Text, TextInput, View } from 'react-native';
import { SafeAreaView, useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ContactRequestResponse, ContactResponse, UserSummary } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { SafetySheet, type SafetyTarget } from '@/chat/SafetySheet';
import { CopyrightNotice, ErrorText, LinkButton, OutlineButton } from '@/components';
import { Face, useOnline } from '@/Face';
import { contactText, errorText, formatTime, hiddenText, onlineText, privateTexts, requestsTab, t } from '@/i18n';
import { colleaguesOf, incomingRequests, peopleLists, type Colleague, type Person } from '@/people';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

type Tab = 'people' | 'requests' | 'blocked';

interface Row {
  key: string;
  user: UserSummary;
  /** Under the name: the organization shared with a colleague, or when a request was sent. */
  detail: string;
  person: Person | null;
  request: ContactRequestResponse | null;
  blocked?: boolean;
}

/**
 * Contacts (Phase 130): tap a contact or colleague to write to them, find people by name or exact
 * email address and ask them to be a contact, and answer the requests of others.
 */
export default function ContactsScreen() {
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const online = useOnline();
  const params = useLocalSearchParams<{ tab?: string }>();
  const [tab, setTab] = useState<Tab>(params.tab === 'requests' ? 'requests' : 'people');
  const [contacts, setContacts] = useState<ContactResponse[] | null>(null);
  const [requests, setRequests] = useState<ContactRequestResponse[]>([]);
  const [colleagues, setColleagues] = useState<Colleague[]>([]);
  const [blocked, setBlocked] = useState<ContactResponse[]>([]);
  /** The person whose menu (report, block) is open, and the sheet it leads to (Phase 131). */
  const [menu, setMenu] = useState<UserSummary | null>(null);
  /** Set when the menu can also start a private chat with them (Phase 144). */
  const [menuPerson, setMenuPerson] = useState<Person | null>(null);
  const [safety, setSafety] = useState<SafetyTarget | null>(null);
  const insets = useSafeAreaInsets();
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<{ query: string; users: UserSummary[] } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const search = useRef(0);
  const working = useRef(false);
  const meId = user?.id;

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const [list, pending, away] = await Promise.all([knockTwice.contacts(api), knockTwice.contactRequests(api), knockTwice.blockedPeople(api)]);
      setContacts(list);
      setRequests(pending);
      setBlocked(away);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);

  const loadColleagues = useCallback(async () => {
    if (!api || !meId) return;
    const organizations = await knockTwice.organizations(api);
    // An organization whose members the person may not see is left out.
    const groups = await Promise.all(
      organizations.map(async (organization) => ({ organization, members: await knockTwice.organizationMembers(api, organization.id).catch(() => []) })),
    );
    setColleagues(colleaguesOf(groups, meId));
  }, [api, meId]);

  useFocusEffect(
    useCallback(() => {
      void load();
      loadColleagues().catch(() => undefined);
    }, [load, loadColleagues]),
  );

  useEffect(() => {
    if (!realtime) return;
    const offs = [realtime.onContactsChanged(() => void load()), realtime.onReconnected(() => void load())];
    return () => offs.forEach((off) => off());
  }, [realtime, load]);

  // Asks the server a moment after typing stops; an older answer never replaces a newer one.
  const text = query.trim();
  useEffect(() => {
    const mine = ++search.current;
    if (!api || text.length < 2) {
      setFound(null);
      return;
    }
    const timer = setTimeout(() => {
      knockTwice.findPeople(api, text).then(
        (users) => {
          if (mine === search.current) setFound({ query: text, users });
        },
        (err) => {
          if (mine === search.current) setError(errorText(err));
        },
      );
    }, 300);
    return () => clearTimeout(timer);
  }, [api, text]);

  const lists = useMemo(
    () => peopleLists(text, contacts ?? [], colleagues, requests, found?.query === text ? found.users.filter((u) => u.id !== meId) : []),
    [text, contacts, colleagues, requests, found, meId],
  );

  if (!user) return <Redirect href="/" />;

  /** One action at a time: a second tap while one runs does nothing. */
  const act = async (action: () => Promise<string | null>) => {
    if (working.current) return;
    working.current = true;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      setNotice(await action());
      await load();
    } catch (err) {
      // What was shown may be out of date (a request taken back, for example): show how it is now.
      await load();
      setError(errorText(err));
    } finally {
      working.current = false;
      setBusy(false);
    }
  };

  const write = (person: Person) =>
    act(async () => {
      const conversation = await knockTwice.openDirect(api!, person.user.id, person.organization?.id ?? null);
      router.push({ pathname: '/conversations/[id]', params: { id: conversation.id, title: conversation.title } });
      return null;
    });
  const ask = (target: UserSummary) =>
    act(async () => {
      const status = await knockTwice.requestContact(api!, target.id);
      return contactText(status === 'accepted' ? 'nowContacts' : 'requestSent', { name: target.displayName });
    });
  const accept = (requestId: string, name: string) =>
    act(async () => {
      await knockTwice.acceptContact(api!, requestId);
      return contactText('nowContacts', { name });
    });
  const decline = (requestId: string) =>
    act(async () => {
      await knockTwice.declineContact(api!, requestId);
      return null;
    });
  const cancel = (requestId: string) =>
    act(async () => {
      await knockTwice.cancelContactRequest(api!, requestId);
      return null;
    });

  const unblock = (target: UserSummary) =>
    act(async () => {
      await knockTwice.unblock(api!, target.id);
      return null;
    });

  const incoming = incomingRequests(requests);
  const ofPeople = (people: Person[]): Row[] =>
    people.map((person) => ({ key: person.user.id, user: person.user, detail: person.organization?.name ?? '', person, request: null }));
  const ofRequests = (list: ContactRequestResponse[]): Row[] =>
    list.map((request) => ({ key: request.id, user: request.user, detail: formatTime(request.createdAtUtc), person: null, request }));
  const sections = (
    tab === 'people'
      ? [
          { title: contactText('title'), data: ofPeople(lists.contacts) },
          { title: t.colleagues, data: ofPeople(lists.colleagues) },
          { title: t.otherPeople, data: ofPeople(lists.others) },
        ]
      : tab === 'blocked'
        ? [{ title: t.blocked, data: blocked.map((b): Row => ({ key: b.user.id, user: b.user, detail: '', person: null, request: null, blocked: true })) }]
        : [
          { title: contactText('incoming'), data: ofRequests(incoming) },
          { title: contactText('outgoing'), data: ofRequests(requests.filter((r) => r.direction === 'outgoing')) },
        ]
  ).filter((s) => s.data.length > 0);

  const waiting = !error && (contacts === null || (tab === 'people' && text.length >= 2 && found?.query !== text));
  const emptyText = waiting ? t.loading : tab === 'requests' ? contactText('noRequests') : tab === 'blocked' ? contactText('noBlocked') : text ? contactText('noResults') : t.peopleEmpty;

  const button = (title: string, label: string, onPress: () => void, primary = false) => (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled: busy }}
      disabled={busy}
      onPress={onPress}
      style={{
        paddingHorizontal: 12,
        paddingVertical: 8,
        borderRadius: 8,
        borderWidth: 1,
        borderColor: primary ? palette.primary : palette.border,
        backgroundColor: primary ? palette.primary : palette.bg,
        opacity: busy ? 0.6 : 1,
      }}
    >
      <Text style={{ color: primary ? palette.onPrimary : palette.primary, fontWeight: '600' }}>{title}</Text>
    </Pressable>
  );

  const actions = ({ user: target, person, request, blocked: away }: Row) => {
    const name = target.displayName;
    if (away) return button(contactText('unblock'), t.unblockNamed(name), () => void unblock(target));
    const requestId = request?.id ?? person?.requestId;
    const relation = request?.direction ?? person?.relation;
    if (relation === 'incoming' && requestId) {
      return (
        <>
          {request && button(contactText('decline'), t.declineNamed(name), () => void decline(requestId))}
          {button(contactText('accept'), t.acceptNamed(name), () => void accept(requestId, name), true)}
        </>
      );
    }
    if (relation === 'outgoing' && requestId) {
      return request ? (
        button(contactText('cancel'), t.cancelNamed(name), () => void cancel(requestId))
      ) : (
        <Text style={{ color: palette.muted }}>{t.requested}</Text>
      );
    }
    return relation === 'none' ? button(contactText('add'), t.addNamed(name), () => void ask(target)) : null;
  };

  const tabs: { key: Tab; label: string; count: number }[] = [
    { key: 'people', label: contactText('title'), count: 0 },
    { key: 'requests', label: requestsTab, count: incoming.length },
    { key: 'blocked', label: t.blocked, count: 0 },
  ];

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen options={{ title: contactText('title') }} />
      <ConnectionBanner />
      <View accessibilityRole="tablist" style={{ flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: palette.border }}>
        {tabs.map((x) => (
          <Pressable
            key={x.key}
            accessibilityRole="tab"
            accessibilityState={{ selected: tab === x.key }}
            accessibilityLabel={x.count > 0 ? `${x.label}, ${x.count}` : x.label}
            onPress={() => setTab(x.key)}
            style={{ flex: 1, alignItems: 'center', paddingVertical: 12, borderBottomWidth: 2, borderBottomColor: tab === x.key ? palette.primary : 'transparent' }}
          >
            <Text numberOfLines={1} style={{ color: tab === x.key ? palette.primary : palette.text, fontWeight: '600' }}>
              {x.label}
              {x.count > 0 ? ` ${x.count}` : ''}
            </Text>
          </Pressable>
        ))}
      </View>
      {tab === 'people' && (
        <View style={{ padding: 12, gap: 8, borderBottomWidth: 1, borderBottomColor: palette.border }}>
          <TextInput
            accessibilityLabel={t.peopleSearch}
            placeholder={t.peopleSearch}
            placeholderTextColor={palette.muted}
            value={query}
            onChangeText={(value) => {
              setQuery(value);
              setError(null);
            }}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="email-address"
            returnKeyType="search"
            style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
          />
          <Text style={{ color: palette.muted, fontSize: 12 }}>{contactText('searchHint')}</Text>
          <OutlineButton title={t.newGroup} onPress={() => router.push('/new-group')} />
        </View>
      )}
      {(error || notice) && (
        <View style={{ padding: 12 }}>
          {error ? (
            <ErrorText>{error}</ErrorText>
          ) : (
            <Text accessibilityLiveRegion="polite" style={{ color: palette.text }}>
              {notice}
            </Text>
          )}
        </View>
      )}
      <SectionList
        sections={sections}
        keyExtractor={(row) => row.key}
        keyboardShouldPersistTaps="handled"
        stickySectionHeadersEnabled={false}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void Promise.all([load(), loadColleagues().catch(() => undefined)]).finally(() => setRefreshing(false));
            }}
          />
        }
        ListEmptyComponent={<Text style={{ color: palette.muted, padding: 16 }}>{emptyText}</Text>}
        renderSectionHeader={({ section }) => (
          <Text accessibilityRole="header" style={{ color: palette.muted, fontWeight: '700', paddingHorizontal: 16, paddingTop: 16, paddingBottom: 4 }}>
            {section.title}
          </Text>
        )}
        renderItem={({ item }) => {
          const { person } = item;
          const here = online.has(item.user.id);
          const detail = [here && onlineText, item.detail].filter(Boolean).join(' · ');
          const about = (
            <>
              <Face user={item.user} size={40} online={here} />
              <View style={{ flex: 1, minWidth: 0 }}>
                <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16, fontWeight: '500' }}>
                  {item.user.displayName}
                </Text>
                {!!detail && (
                  <Text numberOfLines={1} style={{ color: palette.muted, fontSize: 13 }}>
                    {detail}
                  </Text>
                )}
              </View>
            </>
          );
          // Buttons go under the name when both do not fit on one line.
          const body = { flex: 1, minWidth: 180, flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 10 } as const;
          return (
            <View
              style={{ flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', justifyContent: 'flex-end', columnGap: 8, paddingHorizontal: 16, borderBottomWidth: 1, borderBottomColor: palette.border }}
            >
              {person && (person.relation === 'contact' || person.organization) ? (
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={here ? `${t.writeTo(item.user.displayName)}, ${onlineText}` : t.writeTo(item.user.displayName)}
                  disabled={busy}
                  onPress={() => void write(person)}
                  style={({ pressed }) => [body, { opacity: pressed ? 0.6 : 1 }]}
                >
                  {about}
                </Pressable>
              ) : (
                <View style={body}>{about}</View>
              )}
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 6 }}>
                {actions(item)}
                {!item.blocked && (
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel={t.moreNamed(item.user.displayName)}
                    onPress={() => {
                      setMenuPerson(person && (person.relation === 'contact' || person.organization) ? person : null);
                      setMenu(item.user);
                    }}
                    style={{ minWidth: 40, minHeight: 40, alignItems: 'center', justifyContent: 'center' }}
                  >
                    <Text style={{ color: palette.muted, fontSize: 20, fontWeight: '700' }}>⋮</Text>
                  </Pressable>
                )}
              </View>
            </View>
          );
        }}
      />
      <Modal visible={!!menu} transparent animationType="slide" onRequestClose={() => setMenu(null)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(null)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        {menu && (
          <View style={{ backgroundColor: palette.bg, padding: 12, paddingBottom: insets.bottom + 12, gap: 4 }}>
            <Text accessibilityRole="header" numberOfLines={1} style={{ color: palette.text, fontWeight: '700', fontSize: 16, padding: 8 }}>
              {menu.displayName}
            </Text>
            {menuPerson && (
              <LinkButton
                title={privateTexts.menuItem}
                onPress={() => {
                  setMenu(null);
                  router.push({ pathname: '/private/new', params: { userId: menu.id, name: menu.displayName, ...(menuPerson.organization ? { org: menuPerson.organization.id } : {}) } });
                }}
              />
            )}
            {(['report', 'block'] as const).map((kind) => (
              <LinkButton
                key={kind}
                title={kind === 'report' ? hiddenText.report : contactText('block')}
                onPress={() => {
                  setMenu(null);
                  setSafety({ kind, person: menu });
                }}
              />
            ))}
            <LinkButton title={t.cancel} onPress={() => setMenu(null)} />
          </View>
        )}
      </Modal>
      <SafetySheet target={safety} onClose={() => setSafety(null)} />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
