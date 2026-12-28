# Phase 145: Saved messages, scheduled messages and reminders in the app

What you save, schedule or ask to be reminded of on the web now works on the phone too, with the same lists on both.

## Save a message

Touch and hold it and choose **Save**. Only you see what you saved. The list is in **Activity → Saved**.

## Send later

- Write the message, then hold **Send**, or tap **+ → Send later…**. Replies, mentions, files and thread replies work as usual.
- Choose in 20 minutes, 1 hour, 3 hours, tomorrow or next Monday at 9:00, or any day and time up to 30 days ahead.
- The server sends the message, so the phone can be off by then.
- **Activity → Scheduled** lists what is waiting. There you can change the text or the time, or cancel it. A message that could
  not be sent stays in the list with the reason, and the tab shows how many there are.

## Remind me

- Touch and hold a message and choose **Remind me…**, up to a year ahead.
- At that time you get a notification that opens the message.
- **Activity → Reminders** shows the ones that came due first, until you choose **Done**. The number on **Activity** above the
  chats counts them along with your mentions.

Changes made in the browser or on another phone appear at once.

## Upgrading

Update the app only; the server needs nothing new. The app has one new package, `@react-native-community/datetimepicker` (MIT),
which shows the phone's own date and time pickers.

## Known limits

- Scheduling and reminders need a connection. If scheduling fails, what you wrote stays in the message field.
- The replied-to message and the files of a scheduled message cannot be changed, only its text and time. The same is true on the web.
- When you can no longer write in a conversation, for example because you were removed, the reason says only that the message
  could not be sent.
- The iPhone part, with its own date and time wheel, was not run: there was no Mac.
- Reminders to a closed app use push notifications, which were not tried with Google's and Apple's real services.

## For developers

- Lists: `mobile/src/PlanningLists.tsx`. The choice of a time: `src/chat/TimeSheet.tsx`. The quick times moved to
  `planningTimes.ts` in the web app's `shared` folder, used by both apps.
- `Realtime.onPlanning` passes on `PlanningChanged`.
- Live events never say whether you saved a message; `upsertEntry` keeps what is known.

## To check on real phones

1. Schedule a message with a photo, close the app, and see it arrive.
2. Pick a day and time of your own, on Android and on an iPhone.
3. Set a reminder, close the app, and tap the notification.
4. Change a scheduled message on the web while its list is open on the phone.
