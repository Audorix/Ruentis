import { useEffect, useState } from 'react';
import { KeyboardAvoidingView, Modal, Platform, Pressable, ScrollView, Switch, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { reportReasons, type ReportReason, type UserSummary } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { ErrorText, LinkButton, PrimaryButton } from '@/components';
import { blockText, contactText, errorText, reportReason, reportText, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** What the sheet is about: blocking somebody, or reporting them or one of their messages (Phase 131). */
export interface SafetyTarget {
  kind: 'block' | 'report';
  person: UserSummary;
  conversationId?: string;
  messageId?: string;
  /** The organization of the chat, whose owners and administrators review the report; absent for personal chats. */
  organizationName?: string | null;
}

export function SafetySheet({ target, onClose }: { target: SafetyTarget | null; onClose: () => void }) {
  // iOS refuses to open a sheet while another one (the message actions) is still closing.
  const [visible, setVisible] = useState(false);
  useEffect(() => {
    if (!target) {
      setVisible(false);
      return;
    }
    const timer = setTimeout(() => setVisible(true), Platform.OS === 'ios' ? 450 : 0);
    return () => clearTimeout(timer);
  }, [target]);
  return (
    <Modal visible={visible && !!target} transparent animationType="slide" onRequestClose={onClose}>
      {/* A new target starts with an empty form. */}
      {target && <Sheet key={`${target.kind}-${target.messageId ?? target.person.id}`} target={target} onClose={onClose} />}
    </Modal>
  );
}

function Sheet({ target, onClose }: { target: SafetyTarget; onClose: () => void }) {
  const { api, blocked } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [reason, setReason] = useState<ReportReason | null>(null);
  const [comment, setComment] = useState('');
  const [alsoBlock, setAlsoBlock] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const name = target.person.displayName;
  const canBlock = !blocked.has(target.person.id);
  const text = { color: palette.text, fontSize: 16 };
  const muted = { color: palette.muted };

  const run = async (action: () => Promise<void>) => {
    if (!api || busy) return;
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };
  const block = () =>
    run(async () => {
      await knockTwice.block(api!, target.person.id);
      onClose();
    });
  const send = () =>
    run(async () => {
      if (!reason) return;
      await knockTwice.report(api!, {
        conversationId: target.conversationId ?? null,
        messageId: target.messageId ?? null,
        userId: target.person.id,
        reason,
        comment: comment.trim() || null,
      });
      if (!canBlock || !alsoBlock) setDone(reportText('sent'));
      else await knockTwice.block(api!, target.person.id).then(() => setDone(reportText('sentBlocked', { name })), () => setDone(reportText('blockFailed', { name })));
    });

  const title =
    target.kind === 'block' ? blockText('title', { name }) : target.messageId ? reportText('messageTitle') : reportText('personTitle', { name });
  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={{ flex: 1, justifyContent: 'flex-end', backgroundColor: 'rgba(0,0,0,0.35)' }}>
      <Pressable accessibilityLabel={t.close} onPress={onClose} style={{ flex: 1, minHeight: 40 }} />
      <View accessibilityViewIsModal style={{ flexShrink: 1, backgroundColor: palette.bg, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
        <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ padding: 16, paddingBottom: insets.bottom + 16, gap: 12 }}>
          <Text accessibilityRole="header" style={{ color: palette.text, fontSize: 18, fontWeight: '700' }}>
            {title}
          </Text>
          {error && <ErrorText>{error}</ErrorText>}
          {done ? (
            <>
              <Text accessibilityLiveRegion="polite" style={text}>
                {done}
              </Text>
              <PrimaryButton title={reportText('done')} onPress={onClose} />
            </>
          ) : target.kind === 'block' ? (
            <>
              <Text style={text}>{blockText('text')}</Text>
              <PrimaryButton title={contactText('block')} busy={busy} onPress={() => void block()} />
              <LinkButton title={t.cancel} onPress={onClose} />
            </>
          ) : (
            <>
              <Text style={muted}>
                {target.organizationName ? reportText('toOrganization', { organization: target.organizationName }) : reportText('toInstallation')}{' '}
                {reportText(target.messageId ? 'seeMessage' : 'seePerson')} {reportText('notTold', { name })}
              </Text>
              <Text style={{ color: palette.text, fontWeight: '600' }}>{reportText('reason')}</Text>
              <View accessibilityRole="radiogroup" accessibilityLabel={reportText('reason')}>
                {reportReasons.map((value) => (
                  <Pressable
                    key={value}
                    accessibilityRole="radio"
                    accessibilityState={{ checked: reason === value }}
                    onPress={() => setReason(value)}
                    style={{ flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 44 }}
                  >
                    <View style={{ width: 22, height: 22, borderRadius: 11, borderWidth: 2, borderColor: reason === value ? palette.primary : palette.muted, alignItems: 'center', justifyContent: 'center' }}>
                      {reason === value && <View style={{ width: 10, height: 10, borderRadius: 5, backgroundColor: palette.primary }} />}
                    </View>
                    <Text style={[text, { flex: 1 }]}>{reportReason(value)}</Text>
                  </Pressable>
                ))}
              </View>
              <TextInput
                accessibilityLabel={reportText('comment')}
                placeholder={reportText('comment')}
                placeholderTextColor={palette.muted}
                multiline
                maxLength={1000}
                value={comment}
                onChangeText={setComment}
                style={{ minHeight: 72, textAlignVertical: 'top', borderWidth: 1, borderColor: palette.border, borderRadius: 10, padding: 10, color: palette.text, backgroundColor: palette.surface }}
              />
              {canBlock && (
                <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}>
                  <Text style={[text, { flex: 1 }]}>{reportText('block', { name })}</Text>
                  <Switch accessibilityLabel={reportText('block', { name })} value={alsoBlock} onValueChange={setAlsoBlock} />
                </View>
              )}
              <PrimaryButton title={reportText('send')} busy={busy} disabled={!reason} onPress={() => void send()} />
              <LinkButton title={t.cancel} onPress={onClose} />
            </>
          )}
        </ScrollView>
      </View>
    </KeyboardAvoidingView>
  );
}
