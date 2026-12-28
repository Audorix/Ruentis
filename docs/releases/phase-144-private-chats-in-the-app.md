# Phase 144: Temporary private chats in the app

Chats that are never saved now work on the phone, as they do on the web.

## Start one

Open **Details** in a chat with one person, or the menu beside a name in **Contacts**, and choose **Private chat**. The app first
shows what that means: nothing goes into the chat history, and the chat ends with your sign-in on this phone. The other person
has 10 minutes to accept.

## While it lasts

- A dark violet line above your chats leads to running private chats and invitations. The screens have the same colour, so
  nobody mistakes them for a normal chat.
- Send text, photos, documents and pictures from the camera. The end of a chat, or leaving its screen, erases the copies the app
  made to show them.
- The person who started it can end it at any time. The other person can close it and open it again until then.
- When a chat ends, its messages disappear from the screen and the app says why.

## What the phone does not keep

- Messages and drafts exist only on the open screen. They are not kept for reading offline, and unsent ones are not kept either.
- The app no longer lets Android cache the server's answers. Before, some with ordinary messages could stay on the phone after
  signing out. What an earlier version cached stays until Android replaces it or the app's cache is cleared.
- While a private chat is open, the app is hidden among the recent apps once you leave it, whatever your setting.
- Notifications never say what was written. An open app names who writes. **When the app is closed, only invitations arrive, and
  without a name**: "You are invited to a private chat". Later messages wait until you open the app.

## Upgrading

Update the server and the app. There are no new settings, database changes or packages.

- Private chats in the app also work with a server of an earlier version. Invitations then arrive only while the app is open.
- Browsers with notifications turned on get the same invitation while Knock Twice is closed there.

## Known limits

- The other person can still copy text, save files or take screenshots. On Android 12 and earlier, the phone blocks screenshots
  while a private chat is open.
- Android shows the live screen when you open the list of recent apps straight from the app, and hides it once you have gone to
  another app or the home screen. The same is true of **Hide chats in the app switcher** (Phase 143).
- A file handed to another app is in that app's hands: the end of the chat does not erase it there.
- Leaving the screen discards a message you have not sent.
- No voice notes, replies, reactions or typing display, as on the web.
- Taking an invitation back and sending it again notifies a closed app only once in 10 minutes. During quiet hours it does not at
  all; the invitation waits in the app until it runs out.
- The iPhone part was not run: there was no Mac. Invitations to a closed app were tested against imitations of Google's and
  Apple's services.

## For developers

- Screens: `mobile/src/app/private/`; shared parts in `src/chat/PrivateParts.tsx`, rules in `src/privateChats.ts`. Nothing there
  may write to `LocalStore`, `Outbox` or `OfflineCopy`.
- Files go to a folder of their own in the cache (`clearPrivateFiles`), also erased at the next start. Pictures are shown from
  there and not by address, because the phone would keep those.
- `PaletteContext` gives a part of the app its own colours; `appLock.conceal()` hides it in the app switcher.
- On the server, `PrivateChatMaintenanceService` sends invitations with `NotificationService.PushPrivateInvitationAsync`. Nothing
  about them is stored. `PushPayload.Lifetime` makes the push services drop them once the invitation has run out.

## To check on real phones

1. Invite somebody whose app is closed: the notification has no name, and tapping it opens the invitation.
2. Exchange text, a photo, a document and a video; open each one.
3. End the chat while the other person has a photo open.
4. Go to the home screen with a private chat open and the setting off, then look at the app switcher.
5. Leave the app for a while during a private chat and come back: the messages are there again.
6. Sign out while a private chat you started is running: it ends for the other person.
