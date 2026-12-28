import type { PermissionResponse } from 'expo';
import { Alert, Linking } from 'react-native';
import { t } from '@/i18n';

/** Asks for the camera or microphone. After a refusal the phone does not ask again: then it says where to allow it. */
export async function allowed(ask: () => Promise<PermissionResponse>, denied: string): Promise<boolean> {
  const answer = await ask();
  if (answer.granted) return true;
  if (!answer.canAskAgain) {
    Alert.alert(t.permissionTitle, denied, [
      { text: t.cancel, style: 'cancel' },
      { text: t.openPhoneSettings, onPress: () => void Linking.openSettings().catch(() => undefined) },
    ]);
  }
  return false;
}
