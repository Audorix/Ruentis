import { Redirect, router, Stack, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, TextInput, View } from 'react-native';
import { SafeAreaView, useSafeAreaInsets } from 'react-native-safe-area-context';
import type { OrganizationMembersResponse, SupportConversationResponse, SupportPriority, SupportStatus, UserSummary } from '@contracts';
import { knockTwice, type SupportAgentResponse } from '@/api/knockTwice';
import { Choices, CopyrightNotice, ErrorText, LinkButton, OutlineButton, PrimaryButton, SmallButton } from '@/components';
import { Face } from '@/Face';
import { errorText, fill, formatTime, support, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { assignment, newTag, possibleAssignees } from '@/support';
import { useCaseChange, useCaseEvents } from '@/support/useCase';
import { usePalette } from '@/theme';

const statuses: readonly SupportStatus[] = ['open', 'pending', 'closed'];
const priorities: readonly SupportPriority[] = ['low', 'normal', 'high', 'urgent'];
const noteLength = 4000;

/** About a support case (Phase 141): its status, who handles it (with a note for them), priority, subject and tags. */
export default function ManageCaseScreen() {
  const { id, org } = useLocalSearchParams<{ id: string; org?: string }>();
  const { api, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [item, setItem] = useState<SupportConversationResponse | null>(null);
  const [members, setMembers] = useState<OrganizationMembersResponse['members']>([]);
  const [agents, setAgents] = useState<SupportAgentResponse[]>([]);
  const [known, setKnown] = useState<string[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  /** The colleague chosen for a handoff, before it is confirmed. `from` had the case then; without it, whoever has it now. */
  const [handoff, setHandoff] = useState<{ to: UserSummary; from?: string | null; note: string } | null>(null);
  const [subject, setSubject] = useState<string | null>(null);
  const [tag, setTag] = useState('');

  const load = useCallback(async () => {
    if (!api) return;
    try {
      setItem(await knockTwice.supportCase(api, id));
      setLoadError(null);
    } catch (err) {
      setLoadError(errorText(err));
    }
    if (org) knockTwice.supportAgents(api, org).then(setAgents, () => undefined);
  }, [api, id, org]);
  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );
  useCaseEvents(id, load);
  useEffect(() => {
    if (!api || !org) return;
    knockTwice.organizationMembers(api, org).then(setMembers, () => undefined);
    knockTwice.supportTags(api, org).then((list) => setKnown(list.map((entry) => entry.tag)), () => undefined);
  }, [api, org]);

  const { busy, change } = useCaseChange(setItem, load, setError);
  const people = useMemo(() => possibleAssignees(members, item?.assignedTo ?? null, user?.id), [members, item?.assignedTo, user?.id]);

  if (!user) return <Redirect href="/" />;

  const problem = error ?? loadError;
  const heading = { color: palette.text, fontWeight: '700', fontSize: 16 } as const;
  const muted = { color: palette.muted } as const;
  const field = { borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface } as const;
  const set = (values: Parameters<typeof knockTwice.changeCase>[2]) => change((client) => knockTwice.changeCase(client, id, values));

  const current = item?.assignedTo?.id ?? null;
  /** Yourself or nobody applies at once; a colleague may need to know something first. */
  const choose = (person: UserSummary | null) => {
    if ((person?.id ?? null) === current) return;
    if (person && person.id !== user.id) {
      setHandoff({ to: person, from: current, note: '' });
      return;
    }
    setHandoff(null);
    void change((client) => knockTwice.assignCase(client, id, assignment(person?.id ?? null, current)));
  };
  const transfer = async () => {
    if (!handoff) return;
    const done = await change((client) => knockTwice.assignCase(client, id, assignment(handoff.to.id, handoff.from === undefined ? current : handoff.from, handoff.note)));
    // Refused because somebody else has it now, whom the list shows: the next try is about that person.
    if (done) setHandoff(null);
    else setHandoff((now) => now && { ...now, from: undefined });
  };

  const about = (person: UserSummary) => {
    const agent = agents.find((a) => a.user.id === person.id);
    if (!agent) return null;
    return [
      support.agents.availability[agent.availability],
      agent.availability !== 'offline' && !agent.online && support.agents.notConnected,
      fill(support.agents.load, { open: String(agent.openCases), capacity: String(agent.capacity), pending: String(agent.pendingCases) }),
    ]
      .filter(Boolean)
      .join(' · ');
  };

  const tags = item?.tags ?? [];
  const typed = tag.trim().toLowerCase();
  const suggested = known.filter((name) => !tags.includes(name) && (!typed || name.includes(typed))).slice(0, 8);
  const addTag = async (name: string) => {
    const added = newTag(name, tags);
    if (!added || (await set({ tags: [...tags, added] }))) setTag('');
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.supportManageTitle }} />
      <ConnectionBanner />
      {problem && (
        <View style={{ paddingHorizontal: 16, paddingVertical: 10 }}>
          <ErrorText>{problem}</ErrorText>
        </View>
      )}
      {!item ? (
        <View style={{ flex: 1, padding: 16 }}>{!problem && <Text style={muted}>{t.loading}</Text>}</View>
      ) : (
        <ScrollView style={{ flex: 1 }} keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, gap: 22 }}>
          <View style={{ gap: 2 }}>
            <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 20, fontWeight: '700' }}>
              {[item.visitorName, item.caseNumber && `#${item.caseNumber}`].filter(Boolean).join(' · ')}
            </Text>
            <Text style={muted}>{[t.supportFrom(item.widgetName ?? support.website), formatTime(item.createdAtUtc)].join(' · ')}</Text>
            {!!item.replyEmail && <Text style={muted}>{`${support.replyEmail} ${item.replyEmail} (${support.replyEmailUnverified})`}</Text>}
          </View>

          <View style={{ gap: 8 }}>
            <Text accessibilityRole="header" style={heading}>
              {t.supportStatus}
            </Text>
            <Choices
              label={t.supportStatus}
              items={statuses.map((status) => ({ id: status, name: support.statuses[status] }))}
              value={item.status}
              onChange={(next) => {
                if (next !== item.status) void set({ status: next as SupportStatus });
              }}
            />
          </View>

          <View style={{ gap: 4 }}>
            <Text accessibilityRole="header" style={heading}>
              {support.assignee}
            </Text>
            <View accessibilityRole="radiogroup" accessibilityLabel={support.assignee}>
              {[null, ...people].map((person) => {
                const checked = (person?.id ?? null) === current;
                const name = !person ? support.unassigned : person.id === user.id ? fill(support.you, { name: person.displayName }) : person.displayName;
                const detail = person && about(person);
                return (
                  <Pressable
                    key={person?.id ?? 'nobody'}
                    accessibilityRole="radio"
                    accessibilityLabel={[name, detail].filter(Boolean).join(', ')}
                    accessibilityState={{ checked, disabled: busy }}
                    disabled={busy}
                    onPress={() => choose(person)}
                    style={{ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 52, paddingHorizontal: 8, borderRadius: 8, backgroundColor: handoff && handoff.to.id === person?.id ? palette.surface : 'transparent' }}
                  >
                    {person ? <Face user={person} /> : <View style={{ width: 36, height: 36, borderRadius: 18, borderWidth: 1, borderStyle: 'dashed', borderColor: palette.border }} />}
                    <View style={{ flex: 1, minWidth: 0 }}>
                      <Text numberOfLines={1} style={{ color: palette.text, fontSize: 16, fontWeight: checked ? '700' : '400' }}>
                        {name}
                      </Text>
                      {!!detail && <Text style={{ color: palette.muted, fontSize: 13 }}>{detail}</Text>}
                    </View>
                    {checked && <Text style={{ color: palette.primary, fontSize: 18, fontWeight: '700' }}>✓</Text>}
                  </Pressable>
                );
              })}
            </View>
            {handoff && (
              <View style={{ gap: 10, padding: 12, borderRadius: 10, borderWidth: 1, borderColor: palette.border, backgroundColor: palette.surface }}>
                <Text accessibilityRole="header" accessibilityLiveRegion="polite" style={heading}>
                  {fill(support.transfer.title, { name: handoff.to.displayName })}
                </Text>
                <Text style={muted}>{fill(support.transfer.text, { name: handoff.to.displayName })}</Text>
                <Text style={{ color: palette.text }}>{support.transfer.note}</Text>
                <TextInput
                  accessibilityLabel={support.transfer.note}
                  placeholder={support.transfer.notePlaceholder}
                  placeholderTextColor={palette.muted}
                  value={handoff.note}
                  onChangeText={(note) => setHandoff({ ...handoff, note })}
                  maxLength={noteLength}
                  multiline
                  style={{ ...field, minHeight: 72, textAlignVertical: 'top', borderColor: palette.noteBorder, backgroundColor: palette.note }}
                />
                <PrimaryButton title={support.transfer.confirm} busy={busy} onPress={() => void transfer()} />
                <LinkButton title={t.cancel} onPress={() => setHandoff(null)} />
              </View>
            )}
          </View>

          <View style={{ gap: 8 }}>
            <Text accessibilityRole="header" style={heading}>
              {support.priority.label}
            </Text>
            <Choices
              label={support.priority.label}
              items={priorities.map((priority) => ({ id: priority, name: support.priority[priority] }))}
              value={item.priority ?? 'normal'}
              onChange={(next) => {
                if (next !== item.priority) void set({ priority: next as SupportPriority });
              }}
            />
          </View>

          <View style={{ gap: 8 }}>
            <Text accessibilityRole="header" style={heading}>
              {support.subject}
            </Text>
            <View style={{ flexDirection: 'row', gap: 8 }}>
              <TextInput accessibilityLabel={support.subject} value={subject ?? item.subject ?? ''} onChangeText={setSubject} maxLength={120} style={{ ...field, flex: 1 }} />
              {subject !== null && subject.trim() !== (item.subject ?? '') && (
                <SmallButton
                  primary
                  title={support.saveSubject}
                  label={support.saveSubject}
                  disabled={busy}
                  onPress={() => void set({ subject: subject.trim() || null }).then((done) => done && setSubject(null))}
                />
              )}
            </View>
          </View>

          <View style={{ gap: 8 }}>
            <Text accessibilityRole="header" style={heading}>
              {support.tags.label}
            </Text>
            {tags.length > 0 && (
              <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
                {tags.map((name) => (
                  <Pill key={name} text={`${name} ✕`} label={fill(support.tags.remove, { tag: name })} disabled={busy} filled onPress={() => void set({ tags: tags.filter((other) => other !== name) })} />
                ))}
              </View>
            )}
            <TextInput
              accessibilityLabel={support.tags.add}
              placeholder={support.tags.placeholder}
              placeholderTextColor={palette.muted}
              value={tag}
              onChangeText={setTag}
              onSubmitEditing={() => void addTag(tag)}
              submitBehavior="submit"
              returnKeyType="done"
              maxLength={32}
              autoCapitalize="none"
              autoCorrect={false}
              style={field}
            />
            {(suggested.length > 0 || !!newTag(tag, [...tags, ...suggested])) && (
              <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
                {newTag(tag, [...tags, ...suggested]) && <Pill text={`+ ${newTag(tag, tags)}`} label={support.tags.add} disabled={busy} onPress={() => void addTag(tag)} />}
                {suggested.map((name) => (
                  <Pill key={name} text={`+ ${name}`} label={`${support.tags.add}: ${name}`} disabled={busy} onPress={() => void addTag(name)} />
                ))}
              </View>
            )}
          </View>

          {item.participating && <OutlineButton title={support.openInChats} onPress={() => router.push({ pathname: '/conversations/[id]', params: { id, title: item.visitorName } })} />}
        </ScrollView>
      )}
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}

function Pill({ text, label, filled = false, disabled, onPress }: { text: string; label: string; filled?: boolean; disabled: boolean; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      disabled={disabled}
      hitSlop={4}
      onPress={onPress}
      style={{ paddingHorizontal: 12, paddingVertical: 8, borderRadius: 16, borderWidth: 1, borderColor: palette.border, backgroundColor: filled ? palette.surface : palette.bg }}
    >
      <Text style={{ color: filled ? palette.text : palette.primary }}>{text}</Text>
    </Pressable>
  );
}
