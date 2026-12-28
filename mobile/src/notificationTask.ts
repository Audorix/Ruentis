import * as Notifications from 'expo-notifications';
import * as TaskManager from 'expo-task-manager';
import { Platform } from 'react-native';
import { answerNotification } from './notificationActions';

/**
 * Phase 138: Android runs this when a button of a notification is pressed while the app is in the
 * background or closed. It also runs for each notification that arrives, which needs nothing.
 */
const name = 'knocktwice-notification';

if (Platform.OS === 'android') {
  TaskManager.defineTask<Notifications.NotificationTaskPayload>(name, async ({ data }) => {
    if (data && 'actionIdentifier' in data) await answerNotification(data);
  });
  Notifications.registerTaskAsync(name).catch(() => undefined);
}
