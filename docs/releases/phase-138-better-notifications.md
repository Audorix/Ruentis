# Phase 138: Better notifications in the app

The mobile app tells you about other chats while it is open, shows how much is unread on its icon, and lets you answer
from the notification.

## What people see

- **While the app is open**, a message in another chat shows a banner with a sound. So do reminders and support cases
  assigned to you. The chat you are reading shows none, and muted chats, blocked people and quiet hours are respected.
  This also works with a server that cannot send notifications to phones.
- **Reply** and **Mark as read** are on every message notification. An answer to a reply in a thread goes to the thread.
  - Android sends the answer without opening the app. If that fails, the notification says so, and the answer waits in the
    chat until the app is opened.
  - An iPhone opens the app to send it, because it may stop an app in the background before the answer is out.
- **The number on the icon** is the number of unread messages, without muted and archived chats: the same as in the tab
  title of the web app. See the known limits for Android.
- **Notifications you no longer need** go away when you open the chat, or when the app learns that you read it elsewhere.

## Fixed

- **iPhones:** tapping a notification opened the app but not the conversation. The server sent the address in a place
  the app cannot read. Updating the server is enough.
- **Android:** tapping a notification while the app was closed could end on the chat list instead of in the chat.

## Upgrading

- Update the server. There is no database change and no new setting.
- The app needs a new build. The current app keeps getting notifications from an updated server, without the buttons.
- The next time the app starts, it may ask for permission to show notifications on servers that do not send to phones: the
  banners need it.
- Android notifications are now drawn by the app instead of by Firebase, because Firebase shows no buttons.

## Known limits

- **Android icons:** Android has no number of its own for the whole app. Most phones show a dot, and some, such as
  Samsung's, add up the numbers of the notifications shown.
- With the app closed, the number on an iPhone changes only with the next message, not when you read elsewhere.
- Replies in a thread you follow, that are not shown in the chat, notify only while the app is closed, as on the web.
- Private chats are not in the app and do not notify there.

## Checked

In an Android emulator: banners, replying and marking as read with the app open, in the background and closed, replying in
a thread and without a connection, and opening the chat from a closed app. Pushes were simulated there. Real pushes through
Firebase and Apple, and everything on iPhones, have not been tried yet.

## For developers

- `LiveNotifications.tsx` shows the banners, opens tapped notifications and keeps the icon's number; `notificationActions.ts`
  does what the buttons say, and `notificationTask.ts` runs it on Android without opening the app.
- Messages to Android are data only. The server puts what an iPhone app reads in `body`, next to `aps`.
- The app uses `expo-task-manager` on Android only; a config plugin takes its unused background mode out of iPhone builds.

## To check on real phones

1. With Firebase and Apple set up and the app closed: a message arrives with a sound, and a tap opens the chat.
2. **Reply** and **Mark as read** with the app closed, on Android and iPhone; also for a reply in a thread.
3. The number on the iPhone icon goes up with new messages and down after reading; muted chats do not count.
4. With one chat open, a message in another shows a banner with a sound; one in the open chat does not.
