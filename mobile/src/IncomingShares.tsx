import { router, usePathname } from 'expo-router';
import { useEffect, useRef, useSyncExternalStore } from 'react';
import { AppState, Platform } from 'react-native';
import { onShareArrived, shareInbox } from './incomingShare';
import { useSession } from './session';

/** Opens the screen to pick a chat when another app shares something, once the person is signed in (Phase 142). */
export function IncomingShares() {
  const { ready, user } = useSession();
  const pathname = usePathname();
  const share = useSyncExternalStore(shareInbox.subscribe, shareInbox.current);

  useEffect(() => {
    shareInbox.clean();
    const off = onShareArrived(() => void shareInbox.receive(Platform.OS === 'android'));
    if (Platform.OS !== 'ios') return off;
    // The extension on an iPhone leaves the share for the app, also when it could not open it.
    void shareInbox.receive(false);
    const subscription = AppState.addEventListener('change', (state) => {
      if (state === 'active') void shareInbox.receive(false);
    });
    return () => {
      off();
      subscription.remove();
    };
  }, []);

  // Nothing of theirs is left for whoever signs in next. A share that arrives while signed out waits for the sign-in.
  const lastUser = useRef(user?.id);
  useEffect(() => {
    if (lastUser.current && lastUser.current !== user?.id) shareInbox.clean();
    lastUser.current = user?.id;
  }, [user?.id]);

  const opened = useRef(0);
  const place = useRef(pathname);
  place.current = pathname;
  // The start screen leads to the chat list, which would take the place of anything opened before it.
  const started = ready && !!user && pathname !== '/';
  const id = share?.id;
  useEffect(() => {
    if (!started || !id || opened.current === id) return;
    opened.current = id;
    if (place.current !== '/share') router.push({ pathname: '/share', params: { from: place.current } });
  }, [started, id]);

  return null;
}
