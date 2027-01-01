import * as Notifications from 'expo-notifications';
import * as TaskManager from 'expo-task-manager';
import { Platform } from 'react-native';
import { answerNotification } from './notificationActions';
import { noticeId, showNotice } from './phoneNotice';

/**
 * Phase 138: Android runs this when a button of a notification is pressed while the app is in the
 * background or closed. It also runs for each notification that arrives. One from the push gateway
 * (Phase 126) says nothing yet: its text comes from the server. The others show themselves.
 */
const name = 'ruentis-notification';

if (Platform.OS === 'android') {
  TaskManager.defineTask<Notifications.NotificationTaskPayload>(name, async ({ data }) => {
    if (!data) return;
    if ('actionIdentifier' in data) {
      await answerNotification(data);
      return;
    }
    const id = noticeId(data.data);
    if (id) await showNotice(id).catch(() => undefined);
  });
  Notifications.registerTaskAsync(name).catch(() => undefined);
}
