import * as SecureStore from 'expo-secure-store';
import { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Modal, ScrollView, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { SupportHelpAvailabilityResponse, SupportHelpKind, SupportHelpResponse } from '@contracts';
import { ruentis } from '@/api/ruentis';
import { ErrorText, LinkButton, PrimaryButton } from '@/components';
import { errorText, fill, language, receiverText, support, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

const kinds: SupportHelpKind[] = ['summary', 'reply', 'answer', 'handoff'];
const forCustomer = (kind: SupportHelpKind) => kind === 'reply' || kind === 'answer';

/** Phase 97: AI drafts a summary, a reply, a handoff note or (Phase 99) an answer from the approved knowledge when an agent asks. The text goes into a field here, and a person sends it. */
export function CaseHelp({ caseId, onUse }: { caseId: string; onUse: (target: 'reply' | 'note', text: string) => void }) {
  const { api, user } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [found, setFound] = useState<SupportHelpAvailabilityResponse | null>(null);
  const [open, setOpen] = useState(false);
  const [asking, setAsking] = useState<SupportHelpKind | null>(null);
  const [busy, setBusy] = useState(false);
  const [draft, setDraft] = useState<(SupportHelpResponse & { kind: SupportHelpKind }) | null>(null);
  const [error, setError] = useState<string | null>(null);
  // A draft that arrives after the sheet was closed is dropped.
  const request = useRef(0);

  useEffect(() => {
    if (!api) return;
    let current = true;
    ruentis.caseHelp(api, caseId).then((value) => current && setFound(value), () => undefined);
    return () => {
      current = false;
    };
  }, [api, caseId]);
  if (!api || !found?.receiver) return null;

  const receiver = receiverText(found.receiver);
  const key = `ruentis.supportHelp.${user?.id}`;
  const close = () => {
    request.current++;
    setOpen(false);
    setAsking(null);
    setBusy(false);
    setDraft(null);
    setError(null);
  };
  const write = async (kind: SupportHelpKind) => {
    const mine = ++request.current;
    setAsking(null);
    setDraft(null);
    setError(null);
    setBusy(true);
    try {
      const made = await ruentis.draftForCase(api, caseId, kind, language);
      if (mine === request.current) setDraft({ ...made, kind });
    } catch (err) {
      if (mine === request.current) setError(errorText(err));
    } finally {
      if (mine === request.current) setBusy(false);
    }
  };
  const ask = async (kind: SupportHelpKind) => {
    if ((await SecureStore.getItemAsync(key).catch(() => null)) === receiver) return write(kind);
    setDraft(null);
    setAsking(kind);
  };
  const agree = (kind: SupportHelpKind) => {
    void SecureStore.setItemAsync(key, receiver).catch(() => undefined);
    void write(kind);
  };

  const plain = { color: palette.text, fontSize: 16 };
  const muted = { color: palette.muted };
  return (
    <>
      <LinkButton title={support.help.title} onPress={() => setOpen(true)} />
      <Modal visible={open} animationType="slide" onRequestClose={close}>
        <View style={{ flex: 1, paddingTop: insets.top, backgroundColor: palette.bg }}>
          <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingHorizontal: 16, paddingVertical: 8 }}>
            <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 18, fontWeight: '700' }}>{support.help.title}</Text>
            <LinkButton title={t.close} onPress={close} />
          </View>
          <ScrollView contentContainerStyle={{ padding: 16, paddingBottom: insets.bottom + 16, gap: 16 }}>
            {asking ? (
              <>
                <Text accessibilityRole="header" style={{ ...plain, fontWeight: '700' }}>{support.help.consentTitle}</Text>
                <Text style={plain}>{fill(support.help.consentText, { receiver })}</Text>
                <PrimaryButton title={support.help.consent} onPress={() => agree(asking)} />
                <LinkButton title={t.cancel} onPress={() => setAsking(null)} />
              </>
            ) : busy ? (
              <View accessibilityLiveRegion="polite" style={{ flexDirection: 'row', gap: 12, alignItems: 'center' }}>
                <ActivityIndicator color={palette.primary} />
                <Text style={muted}>{support.help.writing}</Text>
              </View>
            ) : (
              <>
                {error && <ErrorText>{error}</ErrorText>}
                {draft && (
                  <>
                    <Text style={muted}>
                      <Text style={{ fontWeight: '700', color: palette.text }}>{draft.text ? support.help[`${draft.kind}Done`] : support.help.answerNone}</Text>
                      {draft.text ? ` ${forCustomer(draft.kind) ? support.help.checkReply : support.help.check}` : ''}
                      {draft.partial ? ` ${support.help.partial}` : ''}
                    </Text>
                    {!!draft.text && <Text selectable style={plain}>{draft.text}</Text>}
                    {!!draft.missing && <Text style={muted}>{fill(support.help.missing, { text: draft.missing })}</Text>}
                    {!!draft.sources?.length && (
                      <View style={{ gap: 8 }}>
                        <Text style={muted}>{fill(draft.sources.length === 1 ? support.help.sources_one : support.help.sources_other, { count: String(draft.sources.length) })}</Text>
                        {draft.sources.map((source, index) => (
                          <Text key={index} style={muted}>
                            <Text style={{ fontWeight: '700', color: palette.text }}>{source.title}</Text>{`\n“${source.quote}”`}
                          </Text>
                        ))}
                      </View>
                    )}
                    {!!draft.text && (
                      <PrimaryButton
                        title={forCustomer(draft.kind) ? support.help.putReply : support.help.putNote}
                        onPress={() => {
                          onUse(forCustomer(draft.kind) ? 'reply' : 'note', draft.text);
                          close();
                        }}
                      />
                    )}
                  </>
                )}
                {kinds.filter((kind) => kind !== 'answer' || found.answers).map((kind) => <LinkButton key={kind} title={support.help[kind]} onPress={() => void ask(kind)} />)}
              </>
            )}
          </ScrollView>
        </View>
      </Modal>
    </>
  );
}
