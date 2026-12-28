import { useEffect, type ReactNode } from 'react';
import { AccessibilityInfo, ActivityIndicator, Linking, Platform, Pressable, ScrollView, StyleSheet, Switch, Text, TextInput, View, type TextInputProps } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { t } from './i18n';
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

/** Beside others in a row; `label` says what it is about for screen readers. */
export function SmallButton({ title, label, primary, disabled, onPress }: { title: string; label: string; primary?: boolean; disabled?: boolean; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled: !!disabled }}
      disabled={disabled}
      onPress={onPress}
      style={{ paddingHorizontal: 14, paddingVertical: 10, borderRadius: 8, borderWidth: 1, borderColor: primary ? palette.primary : palette.border, backgroundColor: primary ? palette.primary : palette.bg, opacity: disabled ? 0.6 : 1 }}
    >
      <Text style={{ color: primary ? palette.onPrimary : palette.primary, fontWeight: '600' }}>{title}</Text>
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

/** One choice out of a few, side by side; scrolls when they do not fit. */
export function Choices({ label, items, value, onChange }: { label: string; items: readonly { id: string; name: string }[]; value: string; onChange: (id: string) => void }) {
  const palette = usePalette();
  return (
    <ScrollView horizontal showsHorizontalScrollIndicator={false} keyboardShouldPersistTaps="handled" accessibilityRole="radiogroup" accessibilityLabel={label} style={{ flexGrow: 0 }} contentContainerStyle={{ gap: 8 }}>
      {items.map((item) => {
        const selected = item.id === value;
        return (
          <Pressable
            key={item.id}
            accessibilityRole="radio"
            accessibilityState={{ checked: selected }}
            onPress={() => onChange(item.id)}
            style={{ paddingHorizontal: 14, paddingVertical: 8, borderRadius: 18, borderWidth: 1, borderColor: selected ? palette.primary : palette.border, backgroundColor: selected ? palette.primary : palette.bg }}
          >
            <Text style={{ color: selected ? palette.onPrimary : palette.text, fontWeight: '600' }}>{item.name}</Text>
          </Pressable>
        );
      })}
    </ScrollView>
  );
}

/** Something that is on or off. The whole row is one button, also for screen readers. */
export function SwitchRow({ label, value, disabled, onChange }: { label: string; value: boolean; disabled?: boolean; onChange: (on: boolean) => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="switch"
      accessibilityLabel={label}
      accessibilityState={{ checked: value, disabled: !!disabled }}
      disabled={disabled}
      onPress={() => onChange(!value)}
      style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12, minHeight: 48 }}
    >
      <Text style={{ color: palette.text, fontSize: 16, flex: 1 }}>{label}</Text>
      <View accessible={false} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
        <Switch value={value} disabled={disabled} onValueChange={onChange} />
      </View>
    </Pressable>
  );
}

/** Android reads a changed text out by itself (`accessibilityLiveRegion`); an iPhone has to be told. */
function useSaid(text: ReactNode) {
  const said = typeof text === 'string' ? text : null;
  useEffect(() => {
    if (Platform.OS === 'ios' && said) AccessibilityInfo.announceForAccessibility(said);
  }, [said]);
}

/** Behind a sheet at the bottom: darkens the page, and a tap closes the sheet. */
export function SheetBack({ onPress }: { onPress: () => void }) {
  return (
    <>
      <Pressable accessibilityRole="button" accessibilityLabel={t.close} onPress={onPress} style={[StyleSheet.absoluteFill, { backgroundColor: 'rgba(0,0,0,0.35)' }]} />
      <View pointerEvents="none" style={{ flex: 1 }} />
    </>
  );
}

/** The entries of such a sheet. They scroll when they do not fit: large text, or a phone on its side. */
export function SheetMenu({ background, padding = 12, children }: { background?: string; padding?: number; children: ReactNode }) {
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  return (
    <ScrollView
      bounces={false}
      style={[layout.sheet, { flexGrow: 0, flexShrink: 1, marginTop: insets.top, backgroundColor: background ?? palette.bg, borderTopLeftRadius: 16, borderTopRightRadius: 16 }]}
      contentContainerStyle={{ gap: 4, paddingTop: 12, paddingHorizontal: padding, paddingBottom: insets.bottom + 12 }}
    >
      {children}
    </ScrollView>
  );
}

/** Says briefly that something was done; read out by screen readers. */
export function NoticeText({ children }: { children: string | null }) {
  const palette = usePalette();
  useSaid(children);
  if (!children) return null;
  return (
    <Text accessibilityLiveRegion="polite" style={{ color: palette.text, backgroundColor: palette.surface, textAlign: 'center', padding: 8 }}>
      {children}
    </Text>
  );
}

export function ErrorText({ children }: { children: ReactNode }) {
  const palette = usePalette();
  useSaid(children);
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
