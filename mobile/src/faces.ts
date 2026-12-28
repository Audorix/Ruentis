import type { ConversationSummaryResponse, UserSummary } from '@contracts';

/** Phase 140: the pictures people made on the web instead of a photo. The library's version is the web's, so they look the same. */
const styles: Record<string, () => unknown> = {
  identicon: () => require('@dicebear/styles/identicon.json'),
  lorelei: () => require('@dicebear/styles/lorelei.json'),
  'pixel-art': () => require('@dicebear/styles/pixel-art.json'),
  shapes: () => require('@dicebear/styles/shapes.json'),
  thumbs: () => require('@dicebear/styles/thumbs.json'),
};
/** Styles the web took away, drawn there with another one from the same seed. */
const retired: Record<string, string> = { 'open-peeps': 'lorelei' };

const keep = 200;
const drawn = new Map<string, string | null>();

/** The picture as SVG; null for a style this app does not know. */
export function drawnFace(savedStyle: string, seed: string): string | null {
  const style = retired[savedStyle] ?? savedStyle;
  const key = `${style}:${seed}`;
  const known = drawn.get(key);
  if (known !== undefined) return known;
  let svg: string | null = null;
  const load = Object.hasOwn(styles, style) ? styles[style] : undefined;
  if (load) {
    try {
      const { Avatar, Style } = require('@dicebear/core/lite') as typeof import('@dicebear/core/lite');
      // The licence notes inside are nothing to draw; they are in the app's list of licences.
      svg = new Avatar(new Style<unknown>(load() as never), { seed, size: 128 }).toString().replace(/<metadata[\s\S]*?<\/metadata>/, '');
    } catch {
      svg = null; // the initials show
    }
  }
  if (drawn.size >= keep) drawn.delete(drawn.keys().next().value!);
  drawn.set(key, svg);
  return svg;
}

/** Whose face stands for a conversation: the other person's in a direct chat, otherwise the first letters of its name. */
export function conversationFace(conversation: Pick<ConversationSummaryResponse, 'id' | 'type' | 'title' | 'counterpart'>): Pick<UserSummary, 'id' | 'avatar'> {
  if (conversation.counterpart) return conversation.counterpart;
  return { id: conversation.id, avatar: { initials: conversation.type === 'channel' ? '#' : initialsOf(conversation.title) } };
}

export const initialsOf = (title: string) =>
  title
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => Array.from(word)[0]!.toUpperCase())
    .join('') || '?';
