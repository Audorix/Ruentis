import { useMemo, useState, type ReactElement } from 'react';
import { FlatList, Pressable, Text, TextInput, View } from 'react-native';
import type { UserSummary } from '@contracts';
import { Initials } from '@/components';
import { candidates } from '@/groups';
import { contactText, groupText, t } from '@/i18n';
import { usePalette } from '@/theme';

/** Choose people by name: for a new group, or to add to a group or channel (Phase 136). */
export function PeoplePicker({ people, inside, selected, onToggle, header }: {
  /** Null while loading. */
  people: readonly UserSummary[] | null;
  /** Yourself and those already taking part: not offered. */
  inside: ReadonlySet<string>;
  selected: ReadonlySet<string>;
  onToggle: (userId: string) => void;
  /** Scrolls away with the list. */
  header?: ReactElement;
}) {
  const palette = usePalette();
  const [query, setQuery] = useState('');
  const shown = useMemo(() => candidates(people ?? [], inside, query), [people, inside, query]);
  return (
    <FlatList
      style={{ flex: 1 }}
      data={shown}
      keyExtractor={(p) => p.id}
      extraData={selected}
      keyboardShouldPersistTaps="handled"
      ListHeaderComponent={
        <View style={{ padding: 16, gap: 12 }}>
          {header}
          <Text accessibilityRole="header" style={{ color: palette.text, fontWeight: '600' }}>
            {groupText('choosePeople')}
          </Text>
          <TextInput
            accessibilityLabel={t.findByName}
            placeholder={t.findByName}
            placeholderTextColor={palette.muted}
            value={query}
            onChangeText={setQuery}
            autoCorrect={false}
            style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
          />
          <Text accessibilityLiveRegion="polite" style={{ color: palette.muted }}>
            {t.selectedPeople(selected.size)}
          </Text>
        </View>
      }
      ListEmptyComponent={
        <Text style={{ color: palette.muted, paddingHorizontal: 16 }}>{people === null ? t.loading : query.trim() ? contactText('noResults') : groupText('noCandidates')}</Text>
      }
      renderItem={({ item }) => {
        const checked = selected.has(item.id);
        return (
          <Pressable
            accessibilityRole="checkbox"
            accessibilityState={{ checked }}
            accessibilityLabel={item.displayName}
            onPress={() => onToggle(item.id)}
            style={({ pressed }) => ({ flexDirection: 'row', alignItems: 'center', gap: 12, paddingHorizontal: 16, paddingVertical: 10, borderBottomWidth: 1, borderBottomColor: palette.border, backgroundColor: pressed ? palette.surface : palette.bg })}
          >
            <Initials user={item} />
            <Text numberOfLines={1} style={{ flex: 1, color: palette.text, fontSize: 16 }}>
              {item.displayName}
            </Text>
            <View style={{ width: 24, height: 24, borderRadius: 6, borderWidth: 2, borderColor: checked ? palette.primary : palette.border, backgroundColor: checked ? palette.primary : palette.bg, alignItems: 'center', justifyContent: 'center' }}>
              {checked && <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>✓</Text>}
            </View>
          </Pressable>
        );
      }}
    />
  );
}

/** Adds or takes out one id. */
export function toggled(selected: ReadonlySet<string>, id: string): ReadonlySet<string> {
  const next = new Set(selected);
  if (!next.delete(id)) next.add(id);
  return next;
}
