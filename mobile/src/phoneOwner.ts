import { requireOptionalNativeModule } from 'expo';
import * as LocalAuthentication from 'expo-local-authentication';
import { Platform } from 'react-native';
import { t } from './i18n';

/** The phone has a fingerprint, a face or at least a PIN that tells its owner. */
export async function canAskForOwner(): Promise<boolean> {
  return (await LocalAuthentication.getEnrolledLevelAsync()) !== LocalAuthentication.SecurityLevel.NONE;
}

/** Fingerprint or face, and the phone's PIN, pattern or password when those do not work. */
export async function askForOwner(): Promise<boolean> {
  return (await LocalAuthentication.authenticateAsync({ promptMessage: t.lock.prompt, cancelLabel: t.cancel })).success;
}

const android = Platform.OS === 'android' ? requireOptionalNativeModule<{ setHidden(hidden: boolean): Promise<void> }>('AppPrivacy') : null;

/** Whether the app switcher shows the chats. */
export async function hideInSwitcher(hidden: boolean): Promise<void> {
  if (Platform.OS === 'android') {
    await android?.setHidden(hidden);
  } else {
    // Left out of the Android app, where loading it fails.
    const capture = require('expo-screen-capture') as typeof import('expo-screen-capture');
    await (hidden ? capture.enableAppSwitcherProtectionAsync(1) : capture.disableAppSwitcherProtectionAsync());
  }
}
