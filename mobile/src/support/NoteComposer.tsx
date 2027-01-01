import { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, Text, TextInput, View } from 'react-native';
import type { SupportNoteResponse } from '@contracts';
import { ruentis } from '@/api/ruentis';
import { errorText, support } from '@/i18n';
import { useSession } from '@/session';
import { below } from '@/support';
import { usePalette } from '@/theme';

const maxLength = 4000;

/** Writes a note for the team. Its own field with its own colour and draft, so it cannot go to the customer by mistake. */
export function NoteComposer({ caseId, insert, onInserted, onSaved, onError }: { caseId: string; /** A draft to put below what is written; `onInserted` takes it away, or it would come again with the field. */ insert: { text: string } | null; onInserted: () => void; onSaved: (note: SupportNoteResponse) => void; onError: (message: string | null) => void }) {
  const { api, store } = useSession();
  const palette = usePalette();
  // With a slash, like a thread's draft: the chat list does not show it.
  const scope = `${caseId}/note`;
  const [text, setText] = useState(() => store?.draft(scope)?.body ?? '');
  const [busy, setBusy] = useState(false);
  const change = (body: string) => {
    setText(body);
    store?.setDraft(scope, { body, synced: !body.trim() });
  };
  const latest = useRef({ text, change, onInserted });
  latest.current = { text, change, onInserted };
  useEffect(() => {
    if (!insert) return;
    latest.current.change(below(latest.current.text, insert.text).slice(0, maxLength));
    latest.current.onInserted();
  }, [insert]);
  const add = async () => {
    if (!api || busy || !text.trim()) return;
    setBusy(true);
    onError(null);
    try {
      const note = await ruentis.addSupportNote(api, caseId, text.trim());
      change('');
      onSaved(note);
    } catch (err) {
      onError(errorText(err));
    } finally {
      setBusy(false);
    }
  };
  const disabled = busy || !text.trim();
  return (
    <View style={{ flexDirection: 'row', gap: 8, padding: 8, borderTopWidth: 1, borderTopColor: palette.noteBorder, marginTop: 8, backgroundColor: palette.note }}>
      <TextInput
        accessibilityLabel={support.noteLabel}
        placeholder={support.notePlaceholder}
        placeholderTextColor={palette.muted}
        value={text}
        onChangeText={change}
        maxLength={maxLength}
        editable={!busy}
        multiline
        style={{ flex: 1, minHeight: 40, maxHeight: 120, borderWidth: 1, borderColor: palette.noteBorder, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: palette.text, backgroundColor: palette.bg }}
      />
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ disabled, busy }}
        disabled={disabled}
        onPress={() => void add()}
        style={{ justifyContent: 'center', paddingHorizontal: 14, borderRadius: 18, borderWidth: 1, borderColor: palette.noteBorder, backgroundColor: palette.bg, opacity: disabled ? 0.5 : 1 }}
      >
        {busy ? <ActivityIndicator color={palette.text} /> : <Text style={{ color: palette.text, fontWeight: '700' }}>{support.addNote}</Text>}
      </Pressable>
    </View>
  );
}
