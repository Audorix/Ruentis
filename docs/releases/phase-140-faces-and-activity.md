# Phase 140: Faces and activity in the app

The mobile app shows who you are talking to, who is there, who is writing, and whether your messages were read, as the web
app does.

## What people see

- **Faces.** Profile photos stand beside chats, people and, in groups and channels, messages. A picture made on the web
  instead of a photo looks the same in the app. Everybody else has their initials, and channels have a **#**.
- **Online.** A green dot, and the word **Online** in the chat, its details and **Contacts**. The app shows it for the same
  people as the web: contacts and those you share a direct chat or group with.
- **Typing.** "Ana is typing…" above the message field. Others see it when you write in the app. In threads it is not told,
  as on the web.
- **Sent, Delivered, Read** beside the time of your messages. In groups it says how many, such as "Read by 2 of 5".

You are online while the app is open. It closes its connection in the background, so you then show as offline.

## Delivered

Until now, a message to somebody who only uses the app went from **Sent** to **Read** and was never **Delivered**. The app now
tells the server when a message has arrived: at once while it is open, and otherwise the next time it is opened. A push
notification alone does not count.

## Upgrading

The app needs a new build, because drawing the pictures needs a new package. The server needs no update, and there are no new
settings or permissions.

## Known limits

- The app shows your own photo in **Settings**, but changing it stays on the web until Phase 143.
- Who read a message in a group is a number, not a list of names, as on the web.
- After opening the app, only the 30 newest unread chats are reported as delivered. Opening another chat marks it as read, as
  before.
- Somebody who was already writing when you open the chat shows as typing only when they next pause and start again.
- Without a connection nobody shows as online. Photos seen before usually still show.

## For developers

- `src/Face.tsx` draws a person or conversation, and `useOnline` says who is online. `faces.ts` draws the pictures made on the
  web; keep `@dicebear/core` and `@dicebear/styles` on the web app's versions, or the same person looks different.
- `receipts.ts` has the marks and `Deliveries`, which reports what arrived. `typing.ts` and `chat/useTyping.ts` have the typing
  signal. The server announces only that typing started and ended, so the app shows it until the end arrives.
  `Realtime.online` is the live list.
- New packages: `react-native-svg`, `@dicebear/core` and `@dicebear/styles`.

## To check on real phones

1. Open the same chat on two devices: write on one, and watch the typing line and the marks on the other.
2. Put the app in the background: the other device shows you as offline a little later.
3. Change your photo on the web, and find it in the app after reloading the chats.
