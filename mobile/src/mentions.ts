import type { MentionCandidate } from '@shared/mentionRules';

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/**
 * The people a text mentions (Phase 137): those picked from the suggestions, and full names typed or
 * kept in a draft, when only one person here has that name.
 */
export function mentionedIds(text: string, candidates: readonly MentionCandidate[], picked: ReadonlyMap<string, string>): string[] {
  const people = candidates.filter((c) => c.kind === 'user' && c.label);
  if (people.length === 0 || !text.includes('@')) return [];
  // Longest first, so "@Ana Diaz" is not taken for "@Ana".
  const names = [...new Set(people.map((p) => p.label))].sort((a, b) => b.length - a.length);
  const found = new Set<string>();
  for (const match of text.matchAll(new RegExp(`(?<![\\p{L}\\p{N}_@])@(${names.map(escape).join('|')})(?![\\p{L}\\p{N}_])`, 'gu'))) {
    const same = people.filter((p) => p.label === match[1]);
    const chosen = same.find((p) => p.id === picked.get(match[1]!)) ?? (same.length === 1 ? same[0] : undefined);
    if (chosen) found.add(chosen.id);
  }
  return [...found];
}

/** Where the caret is after typing: phones report it at different moments, before or after the text. */
export function caretAfter(before: string, after: string): number {
  const shorter = Math.min(before.length, after.length);
  let start = 0;
  while (start < shorter && before[start] === after[start]) start++;
  let end = 0;
  while (end < shorter - start && before[before.length - 1 - end] === after[after.length - 1 - end]) end++;
  return after.length - end;
}
