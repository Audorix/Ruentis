import type { ReactNode } from 'react';
import { ActivityIndicator, Linking, Pressable, Text, TextInput, type TextInputProps } from 'react-native';
import { layout, usePalette } from './theme';

export function Field({ label, ...props }: TextInputProps & { label: string }) {
  const palette = usePalette();
  return (
    <>
      <Text style={{ color: palette.text, fontWeight: '600' }}>{label}</Text>
      <TextInput
        accessibilityLabel={label}
        placeholderTextColor={palette.muted}
        style={[layout.input, { borderColor: palette.border, color: palette.text, backgroundColor: palette.surface }]}
        {...props}
      />
    </>
  );
}

export function PrimaryButton(props: { title: string; busy?: boolean; onPress: () => void; disabled?: boolean }) {
  const palette = usePalette();
  return <FilledButton {...props} background={palette.primary} color={palette.onPrimary} />;
}

function FilledButton({ title, busy, onPress, disabled, background, color }: {
  title: string;
  busy?: boolean;
  onPress: () => void;
  disabled?: boolean;
  background: string;
  color: string;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: !!disabled || !!busy, busy: !!busy }}
      disabled={disabled || busy}
      onPress={onPress}
      style={({ pressed }) => [layout.button, { backgroundColor: background, opacity: disabled || busy ? 0.6 : pressed ? 0.85 : 1 }]}
    >
      {busy ? <ActivityIndicator color={color} /> : <Text style={[layout.buttonText, { color }]}>{title}</Text>}
    </Pressable>
  );
}

/** For what cannot be undone. */
export function DangerButton(props: { title: string; busy?: boolean; onPress: () => void; disabled?: boolean }) {
  const palette = usePalette();
  return <FilledButton {...props} background={palette.danger} color={palette.onDanger} />;
}

/** A second way to do something, beside the main button. */
export function OutlineButton({ title, onPress, disabled }: { title: string; onPress: () => void; disabled?: boolean }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: !!disabled }}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [
        layout.button,
        { borderWidth: 1, borderColor: palette.border, backgroundColor: palette.surface, opacity: disabled ? 0.6 : pressed ? 0.85 : 1 },
      ]}
    >
      <Text style={[layout.buttonText, { color: palette.text }]}>{title}</Text>
    </Pressable>
  );
}

export function LinkButton({ title, onPress }: { title: string; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable accessibilityRole="button" onPress={onPress} style={layout.link}>
      <Text style={{ color: palette.primary, fontWeight: '600' }}>{title}</Text>
    </Pressable>
  );
}

/** Says briefly that something was done; read out by screen readers. */
export function NoticeText({ children }: { children: string | null }) {
  const palette = usePalette();
  if (!children) return null;
  return (
    <Text accessibilityLiveRegion="polite" style={{ color: palette.text, backgroundColor: palette.surface, textAlign: 'center', padding: 8 }}>
      {children}
    </Text>
  );
}

export function ErrorText({ children }: { children: ReactNode }) {
  const palette = usePalette();
  return (
    <Text accessibilityRole="alert" style={{ color: palette.danger }}>
      {children}
    </Text>
  );
}

/**
 * The notice the license requires on every page of the user interface (see LICENSE,
 * "Attribution"). Never translated or changed; hidden only when the server has a branding removal
 * key (auth config `brandingRemoved`).
 */
export function CopyrightNotice({ hidden }: { hidden?: boolean }) {
  const palette = usePalette();
  if (hidden) return null;
  return (
    <Text style={{ color: palette.muted, fontSize: 11, textAlign: 'center', paddingVertical: 4 }}>
      Copyright 2026 KnockTwice by{' '}
      <Text accessibilityRole="link" style={{ color: palette.primary }} onPress={() => void Linking.openURL('https://audorix.com')}>
        audorix.com
      </Text>
    </Text>
  );
}
