import { Text, View } from 'react-native';
import type { SupportConversationResponse } from '@contracts';
import { dueText, support } from '@/i18n';
import { usePalette } from '@/theme';

/** What stands out about a case: urgency, when the first reply is due, where it came from, and its tags. */
export function CaseChips({ case: c }: { case: SupportConversationResponse }) {
  const palette = usePalette();
  const due = c.status === 'open' && c.firstResponseDueAtUtc ? dueText(c.firstResponseDueAtUtc) : null;
  const chips = [
    ...(c.priority === 'urgent' || c.priority === 'high' ? [{ text: support.priority[c.priority], color: c.priority === 'urgent' ? palette.danger : palette.noteBorder }] : []),
    ...(due ? [{ text: due.text, color: due.overdue ? palette.danger : palette.muted }] : []),
    ...(c.isTest ? [{ text: support.test, color: palette.muted }] : []),
    ...(c.viaEmail ? [{ text: support.viaEmail, color: palette.muted }] : []),
    ...(c.tags ?? []).map((text) => ({ text, color: palette.muted })),
  ];
  if (chips.length === 0) return null;
  return (
    <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, paddingVertical: 2 }}>
      {chips.map((chip, index) => (
        <View key={`${index}-${chip.text}`} style={{ borderWidth: 1, borderColor: chip.color, borderRadius: 10, paddingHorizontal: 8, paddingVertical: 1 }}>
          <Text style={{ color: chip.color, fontSize: 12 }}>{chip.text}</Text>
        </View>
      ))}
    </View>
  );
}
