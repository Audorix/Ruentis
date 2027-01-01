import { useState } from 'react';
import { TextInput } from 'react-native';
import { usePalette } from '@/theme';

/** Keeps its own text: the one it began with must not change while somebody types, or the phone puts it back and loses letters. */
export function GrowingField({ label, text, maxLength, placeholder, onChange }: { label: string; text: string; maxLength: number; placeholder?: string; onChange: (text: string) => void }) {
  const palette = usePalette();
  const [start] = useState(text);
  return (
    <TextInput
      accessibilityLabel={label}
      defaultValue={start}
      maxLength={maxLength}
      multiline
      placeholder={placeholder}
      placeholderTextColor={palette.muted}
      onChangeText={onChange}
      style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface, fontSize: 16 }}
    />
  );
}
