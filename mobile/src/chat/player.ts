import { createAudioPlayer, setAudioModeAsync } from 'expo-audio';
import { useSyncExternalStore } from 'react';
import { Playback, type Playing } from './playback';

/** The app's one player for voice notes and other sound. */
export const playback = new Playback(async (uri) => {
  // Also with the iPhone's silent switch on, as in other chat apps: the person asked to hear it.
  await setAudioModeAsync({ allowsRecording: false, playsInSilentMode: true, interruptionMode: 'doNotMix', shouldPlayInBackground: false });
  return createAudioPlayer({ uri }, { updateInterval: 250 });
});

/** Where a file's playback stands; null while another one, or nothing, is open. */
export const usePlaying = (id: string): Playing | null => useSyncExternalStore(playback.subscribe, () => playback.find(id));
export const useSpeed = (): number => useSyncExternalStore(playback.subscribe, () => playback.speed);
