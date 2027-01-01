import * as Clipboard from 'expo-clipboard';
import { useEffect, useMemo, useState } from 'react';
import { Linking, Platform, Pressable, ScrollView, Text, View } from 'react-native';
import { parseBlocks, parseInline, type Inline, type RichTextMentions } from '@shared/messageFormat';
import { formatText } from '@/i18n';
import { openInside } from '@/linkTarget';
import { usePalette, type Palette } from '@/theme';

const mono = Platform.select({ ios: 'Menlo', default: 'monospace' });

/** In the app when it leads to one of the phone's servers (Phase 129), otherwise in the browser. */
export function openLink(href: string): void {
  if (!openInside(href)) void Linking.openURL(href).catch(() => undefined);
}

/** A message's text with its formatting, links and mentions, as the web app shows it (Phase 137). */
export function RichText({ text, mentions, onLongPress }: {
  text: string;
  mentions?: RichTextMentions | undefined;
  /** A long press on a link; elsewhere the message around it takes it. */
  onLongPress?: () => void;
}) {
  const palette = usePalette();
  const blocks = useMemo(() => parseBlocks(text), [text]);
  const line = (value: string) => spans(parseInline(value, mentions), palette, onLongPress);
  const lines = (values: string[]) => values.map((value, i) => [i > 0 ? '\n' : '', ...line(value)]);
  const body = { color: palette.text, fontSize: 16 };
  return (
    <View style={{ gap: 6 }}>
      {blocks.map((block, b) => {
        switch (block.kind) {
          case 'code':
            return <CodeBlock key={b} text={block.text} language={block.language} />;
          case 'quote':
            return (
              <View key={b} style={{ borderStartWidth: 3, borderColor: palette.border, paddingStart: 8 }}>
                <Text selectable style={{ ...body, color: palette.muted }}>
                  {lines(block.lines)}
                </Text>
              </View>
            );
          case 'list':
            return (
              <View key={b} style={{ gap: 2 }}>
                {block.items.map((item, i) => (
                  <View key={i} style={{ flexDirection: 'row', gap: 8 }}>
                    <Text style={body}>{block.ordered ? `${i + 1}.` : '•'}</Text>
                    <Text selectable style={{ ...body, flexShrink: 1 }}>
                      {line(item)}
                    </Text>
                  </View>
                ))}
              </View>
            );
          default:
            return (
              <Text key={b} selectable style={body}>
                {lines(block.lines)}
              </Text>
            );
        }
      })}
    </View>
  );
}

function spans(parts: Inline[], palette: Palette, onLongPress: (() => void) | undefined) {
  return parts.map((part, i): React.ReactNode => {
    if (typeof part === 'string') return part;
    switch (part.kind) {
      case 'code':
        return (
          <Text key={i} style={{ fontFamily: mono, fontSize: 14, backgroundColor: palette.bg }}>
            {part.text}
          </Text>
        );
      case 'link':
        return (
          <Text key={i} accessibilityRole="link" onPress={() => openLink(part.href)} onLongPress={onLongPress} style={{ color: palette.primary, textDecorationLine: 'underline' }}>
            {spans(part.children, palette, onLongPress)}
          </Text>
        );
      case 'mention':
        return (
          <Text key={i} style={part.self ? { color: palette.onPrimary, backgroundColor: palette.primary, fontWeight: '700' } : { color: palette.primary, fontWeight: '600' }}>
            @{part.name}
          </Text>
        );
      default:
        return (
          <Text key={i} style={part.kind === 'strong' ? { fontWeight: '700' } : part.kind === 'em' ? { fontStyle: 'italic' } : { textDecorationLine: 'line-through' }}>
            {spans(part.children, palette, onLongPress)}
          </Text>
        );
    }
  });
}

/** Code keeps its line breaks and scrolls sideways; one tap copies it. */
function CodeBlock({ text, language }: { text: string; language: string }) {
  const palette = usePalette();
  const [copied, setCopied] = useState<boolean | null>(null);
  useEffect(() => {
    if (copied === null) return;
    const timer = setTimeout(() => setCopied(null), copied ? 1800 : 4000);
    return () => clearTimeout(timer);
  }, [copied]);
  return (
    <View style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 8, backgroundColor: palette.bg, overflow: 'hidden' }}>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 16, paddingHorizontal: 10, borderBottomWidth: 1, borderBottomColor: palette.border }}>
        <Text style={{ color: palette.muted, fontSize: 12 }}>{language && language !== 'text' ? language : formatText('plainText')}</Text>
        <Pressable accessibilityRole="button" hitSlop={8} onPress={() => void Clipboard.setStringAsync(text).then(setCopied, () => setCopied(false))} style={{ flexShrink: 1, paddingVertical: 8 }}>
          <Text accessibilityLiveRegion="polite" style={{ color: copied === false ? palette.danger : palette.primary, fontSize: 12, fontWeight: '600' }}>
            {formatText(copied === null ? 'copyCode' : copied ? 'copiedCode' : 'copyFailed')}
          </Text>
        </Pressable>
      </View>
      <ScrollView horizontal contentContainerStyle={{ padding: 10 }}>
        <Text selectable style={{ color: palette.text, fontFamily: mono, fontSize: 13 }}>
          {text}
        </Text>
      </ScrollView>
    </View>
  );
}
