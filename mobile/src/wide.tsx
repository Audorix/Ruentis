import { router, usePathname, useSegments, type Href } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { useWindowDimensions, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { ConversationList } from './chat/ConversationList';
import { ConnectionBanner } from './realtime/ConnectionBanner';
import { useSession } from './session';
import { usePalette } from './theme';

/** Room for the chats beside the open page: a tablet, or an unfolded phone; never a phone on its side. */
export const isWide = (width: number, height: number): boolean => width >= 700 && Math.min(width, height) >= 550;

export function useWide(): boolean {
  const { width, height } = useWindowDimensions();
  return isWide(width, height);
}

/** Pages without the chats beside them: before signing in, and pictures. */
const alone = ['server', 'servers', 'sign-in', 'media'];

/** Phase 146: whether the chats are beside this page now. */
export function useChatsBeside(): boolean {
  const { user } = useSession();
  const segments: readonly string[] = useSegments();
  return useWide() && !!user && segments.length > 0 && !alone.includes(segments[0]!);
}

/** The chat the page beside the list belongs to. */
export const openChat = (pathname: string): string | null => /^\/conversations\/(?!archived$)([^/]+)/.exec(pathname)?.[1] ?? null;

/** Opens a page chosen in the list beside it: in place of the open ones, which Back would otherwise go through. */
function openBeside(href: Href): void {
  if (router.canDismiss()) router.dismissAll();
  router.push(href);
}

/** The list of chats at the side of a wide screen. */
export function ChatsBeside() {
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const { width } = useWindowDimensions();
  const pathname = usePathname();
  // Leaving a page may have changed a draft or a count: the list asks again.
  const [visits, setVisits] = useState(0);
  const before = useRef(pathname);
  useEffect(() => {
    if (before.current !== pathname) setVisits((n) => n + 1);
    before.current = pathname;
  }, [pathname]);
  return (
    <View style={{ width: Math.min(380, Math.max(300, width * 0.36)) + insets.left, paddingTop: insets.top, paddingLeft: insets.left, borderEndWidth: 1, borderColor: palette.border, backgroundColor: palette.bg }}>
      <ConnectionBanner />
      <ConversationList beside visits={visits} open={openBeside} openId={openChat(pathname)} />
    </View>
  );
}
