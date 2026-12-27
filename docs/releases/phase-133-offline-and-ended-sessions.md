# Phase 133: Offline and ended sessions

The mobile app opens without a connection and shows the last chats. When a session was ended elsewhere, the app says so
at sign-in instead of showing errors. See [ADR-058](../ADR.md#adr-058-chats-kept-on-the-phone) for what is kept and when
it is erased.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## Without a connection

- The app opens with the chat list, and with the newest messages of the chats you opened on this phone: up to **50
  messages** in each of the last **30 chats**. A chat you never opened there says that it is not saved on the phone.
- You can write. Messages wait and are sent when the connection is back, as before.
- Messages of people you blocked stay hidden.
- On a slow connection, the app opens after 4 seconds with what it kept and continues in the background.
- The app now keeps trying to connect while it is open, at most 10 seconds apart. Before, it stopped until you left the
  app and came back.
- Back online, the open chat is loaded again: messages edited or deleted meanwhile are corrected, and after a long time
  offline no gap is left in the history.

## When the session has ended

- The app notices at once while it is open, otherwise when it starts. It goes to sign-in, says that the session expired
  or was ended on another device, and fills in the email address.
- The kept chats, the files opened on the phone and the notifications still shown are **erased**.
- **Drafts and unsent messages stay**, not shown, and come back when the same person signs in again. The sign-in page
  says how many messages are waiting.
- Only a clear answer from the server ends the session. A server that is down, or the sign-in page of a Wi-Fi network,
  does not.

## Also fixed

- **Signing out without a connection** did not reach the server, so the app was signed in again at the next start. It
  now tells the server as soon as it starts with a connection.
- **The sign-in page of a Wi-Fi network** could be taken for an answer of the server: a waiting message could be lost.
- Signing out also erases the files opened on the phone.

## Upgrading

Nothing changes on the server, and there is nothing to set. The app keeps chats from its first start with this version.

## Known limits

- A phone that stays offline cannot learn that its session was ended. The kept chats are erased when the app is opened
  after **14 days** without the server, which is how long a session lasts by default.
- The kept chats are protected by the phone's own encryption and screen lock, not by a password of the app.
- Threads, pins, search, Activity and contacts need a connection. Photos and files are not kept on purpose, but the
  phone's own picture cache may still hold photos seen before, also after the session ended.
- On an iPhone, the system may erase the kept chats when storage runs low.

## To check on real phones

1. Open a chat, close the app, switch on airplane mode, open the app: list and chat are there, with the banner.
2. Write a message, switch airplane mode off: it is sent within about 10 seconds.
3. On the web, open **My profile**, then **Sessions**, and end the phone's session while a chat is open in the app: the app
   goes to sign-in with the explanation, and **Back** does not return to the chat. Repeat with the app closed.
4. Sign in again: a waiting message is sent.
5. Sign out in airplane mode, close the app, switch airplane mode off, open it: it asks to sign in.
