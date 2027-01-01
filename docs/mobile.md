# Ruentis mobile app

The Android and iOS app lives in [`mobile/`](../mobile). It is a React Native app built with
[Expo](https://docs.expo.dev/) (SDK 58), separate from the web app, and talks to the same API.
Ruentis is self-hosted, so the app asks for the server address on first start
(`chat.example.com` becomes `https://chat.example.com`) and checks that a Ruentis server
answers there before showing sign-in. A QR code fills the address in: see [connect without typing](#connect-without-typing).

## Connect without typing

Every server has a page **Get the app for your phone** at `https://your-address/get-app`, linked from the sign-in page and from **My profile**.
Nobody needs to be signed in to open it, so you can also send its address to new colleagues (Phase 127).

- **On a computer:** point the phone's camera at the QR code.
- **On the phone:** choose **Open in the app**.

The app then shows the address and asks **Connect to this server?** It contacts nothing before you agree, because anyone can make such a
code. On your other servers you stay signed in.

Without the app, the code opens `ruentis.app`, which says where to get it. That page shows the address too, with a button that opens the app
once it is there. The address of your server is not sent to `ruentis.app`: it stands after the `#` in the link, which browsers keep to
themselves.

The app from the stores connects only to `https://` addresses; on `http://` the page says so. Links open the app directly only when the
website vouches for it: see [links that open the app](mobile-release.md#links-that-open-the-app). Until then they open `ruentis.app`.

## Several servers

One app can hold up to 10 servers, for example your company's and a customer's (Phase 128). You are signed in on each of them separately.

- **Add one:** **Settings → Servers → Add a server**, or its QR code or link.
- **Switch:** with more than one server, a bar above the chats shows which one is open and how many messages are unread on the others. Tap it,
  then the server. Drafts, unsent messages and the chats kept for reading without a connection stay with their server.
- **Notifications** come from every server you are signed in on and say which one they are from. Tapping one opens that server. What
  waits to be sent on the others goes out while the app is open. Notifications and quiet hours are set for each server.
- **Sign out** in the settings leaves the open server only. **Remove** in the list also signs you out there and takes its chats, drafts and unsent
  messages off the phone. The app says first how many messages were not sent yet.
- **The app lock and hiding chats in the app switcher** belong to the phone and cover all servers. Signing out on the lock page signs you out
  everywhere.

Good to know:

- Two addresses with the same host name, such as `chat.example.com` and `chat.example.com:8443`, cannot be in the list together: a phone
  keeps one sign-in per name.
- What you share from another app goes to the open server. Switch first if it is meant for another one.
- While the app is closed, the number on an iPhone's icon is that of the server that sent last. It counts all servers once the app opens.
- A server that sends with its own credentials and is older than this version does not say that a notification is from it. Tapping
  such a notification opens the chat on the open server. Update the server to end that.

## Links to messages and invitations

Links open in the app on whichever server they belong to (Phase 129).

- **On a phone,** open a link to a message, a chat or your invitations in the browser. Above the page, or above the sign-in form, it says
  **Open in the app**. **Stay in the browser** hides that in this browser from then on. Computers and the installed web app do not show it.
- **In the app,** the link goes straight to the message, switching servers if needed. If the app does not know the server, it first asks
  whether to connect, then you sign in, and then the message opens.
- **In a chat in the app,** tapping a link to one of the servers you are signed in on stays in the app.
- **Copy a link** to a message from its menu, on the web or in the app.
- **Invitations:** Ruentis sends no email about them. Choose **Copy invitation link** under the open invitations of an organization or a partner
  room, and send it to the people you invited. It is the same link for everyone and no secret: each person sees only the invitations for the
  address they are signed in with.

A link gives nobody access: without it, the app says that you cannot open that conversation. Links to private chats are not offered, because
opening one is already an answer to its invitation. As with the QR code, `ruentis.app` learns neither the server nor the message. The offer
needs a server with `https://`.

## What the app does

What the first version does (Release 3, Phase 63):

- Server address, then sign-in with email and password, or since Phase 134 in one of the ways below.
- The conversation list with unread counts, kept current by realtime updates; pull to refresh.
- A conversation: history with older pages, live messages, edits and deletions, marking as read,
  and a composer that sends each message once (a client message id per message; a failed send
  shows "Not sent. Tap to try again." and retries with the same id).
- A banner while live updates are reconnecting or offline; after a reconnect, the screen reloads
  what it shows.
- Translation (Phase 89): hold a message to translate it, or tap 🌐 to have the chat translated; **Show original** is on
  every translation, and the language is in the settings. Threads too.
- English and Spanish (from the device language); error messages are the web app's translations.
- The copyright notice the license requires, on every screen (hidden when the server has a
  branding removal key).

Files, threads, reactions and pins (Phase 72):

- Photos show in the conversation. Tapping a file downloads it with your session into the app's cache
  and opens the system's **Open with** sheet, to view it in another app or save it. Photos, sound and
  video open in the app since Phase 139.
- The **+** button next to the composer sends photos and videos (the system photo picker, so no
  photo permission prompt on Android 13 and later) or any file. The installation's size and count
  limits are checked first. When the server scans uploads, the file shows "Checking the file…"
  until it is ready; tap a file to remove it before sending.
- Touch and hold a message for its actions: the six quick reactions, **Reply in thread**, and, for
  those allowed to pin (either person in a direct chat, owners and administrators elsewhere),
  **Pin for everyone** for the message and each of its files. Reaction chips under a message add or
  remove your reaction; changes from others arrive live.
- A thread opens on its own screen with the first message, its replies, **Follow**/**Unfollow**,
  and a composer with **Also send to the conversation**.
- **Pins** in a conversation's header lists pinned messages and files, with unpin for those allowed.

Photos, sound and video (Phase 139):

- Tapping a photo shows it on the whole screen, with the other photos of the message a swipe away. Two fingers or a
  double tap enlarge it. **Share** hands it to another app, or saves it.
- Voice notes and other sound play in the chat, at normal, 1.5 or double speed. Videos play on the whole screen.
- **+ → Take a photo** opens the camera. The microphone, in the place of **Send** while the field is empty, records a voice
  note of up to 5 minutes, to listen to before sending.
- The phone asks for the camera and the microphone the first time each is used. Nothing plays or records in the
  background.
- Files are downloaded before they play, because the phone's players cannot use the app's session (an `HttpOnly` cookie).
  They stay in the app's cache until you sign out.

Faces and activity (Phase 140):

- Profile photos, and the pictures people made on the web, stand beside chats, people and messages in groups.
- A green dot and **Online** show who is there, for the same people as on the web. You are online while the app is open.
- "Ana is typing…" shows above the message field.
- Your messages say **Sent**, **Delivered** or **Read**, in groups with the number of people. A message counts as delivered once
  the app has it, not with the push notification.

Support desk (Phase 141), for support agents, owners and administrators:

- **Support inbox**, above the chats, has your status (available, away or offline) and the cases: yours, waiting, pending and
  resolved. **Take** makes a waiting case yours.
- In a case, **Reply** and **Internal note** are two fields with their own drafts. Your first reply takes part in the case.
- **Help from AI** drafts a summary, a reply or a handoff note, if an owner allowed it (Phase 97), or an answer from the approved
  knowledge with its sources (Phase 99). The draft goes into your field; you send it.
- **Manage** has the status, who handles it (with a note for a handoff), priority, subject and tags.
- Available agents who are not connected get a notification when a customer waits and nobody was assigned.

Capacity, reply targets, statistics, saved replies and support tickets are managed on the web.

Sharing into the app (Phase 142):

- Other apps offer **Ruentis** when sharing photos, files, links or text. Pick a chat: it opens with everything in the
  message field, to be sent with **Send**.
- The app copies shared files into its cache and erases them after the upload. It does not open shared links.

Profile and security (Phase 143), in **Settings**:

- **My profile** has your name, Display ID and photo; **Password** changes it; **Where you are signed in** ends other sessions.
- **Lock the app** asks for fingerprint, face or the phone's PIN when the app starts and after some time away. Messages that
  arrive meanwhile stay unread. The lock belongs to the phone and goes when you are signed out on all servers.
- **Hide chats in the app switcher** keeps messages out of the list of recent apps.

Temporary private chats (Phase 144):

- **Private chat**, in the **Details** of a chat with one person or the menu beside a contact, invites somebody to a chat that is
  never saved. It ends when the person who started it ends it or signs out.
- A line above the chats leads to running private chats and invitations.
- Messages and drafts exist only on the open screen. Copies of files are erased when the chat ends or its screen is left.
- Notifications never show what was written. A closed app is only told of an invitation, without a name.

Saved, scheduled and reminders (Phase 145):

- Touch and hold a message for **Save** and **Remind me…**. Hold **Send**, or use **+ → Send later…**, to send a message later;
  the server sends it, so the phone can be off.
- **Activity** has the lists **Reminders**, **Scheduled** and **Saved**, the same as on the web. Scheduled messages can be
  changed or cancelled there.

Tablets, accessibility and crash reports (Phase 146):

- On a tablet or an unfolded phone, the chats stay on the left and the open page is beside them. The app turns with the device.
- Screen readers: every control has a name, new messages in the open chat are read out, and a message's menu is offered as an
  action, without a long press. Text grows with the phone's text size.
- After a crash, the app asks at the next start whether to send a report to your server. **Settings → Crash reports** has
  **Ask me**, **Always send** and **Never send**. Administrators read the reports on the web, on the **Admin** overview.

Groups, channels and invitations (Phase 136):

- **New group**, under **Contacts**, creates a personal group with your contacts, or one in an organization with its members.
- **Channels**, above the chats, lists the channels of a workspace. **Join** adds you to a public one.
- A line above the chats says when invitations are waiting, to an organization or as a guest to a room.
- **Details** at the top of a conversation has what notifies you, the people and their roles, **Archive** and **Leave**.
  Those who manage a group or channel add and remove people and change roles there.

Creating channels, their settings, teams and inviting people stay on the web.

Formatted messages and mentions (Phase 137): messages show bold, lists, links, quotes and code as on the web. Typing **@**
suggests the people in the conversation, and notifies whoever you pick. The web and mobile apps share the rules, in
`messageFormat.ts` and `mentionRules.ts` of the web app's `shared` folder.

Your own archive (Phase 77): **Archive** in a conversation's **Details** takes it off your list, for you
only. **Archive (n)** at the end of the list opens the archive; **Unarchive** in the conversation puts
it back, and so does a new message unless you muted the conversation.

Search, Activity, drafts and outbox (Phase 73):

- **New chat** and **Contacts** (beside the search field) list your contacts and colleagues. Tap one to write to them.
  The search field there also finds people by exact email address, and **Requests** has the contact requests for you and
  those you sent (Phase 130).
- **Report and block** (Phase 131): press and hold a message, or tap **⋮** beside a person in **Contacts**. The
  **Blocked** tab there lists the people you blocked and unblocks them. In groups and channels, their messages show as
  "Message from a person you blocked" until you tap **Show**. Reports are reviewed on the web.
- **Message basics** (Phase 132): press and hold a message to answer it with a quote, forward it, copy its text, edit it
  (your own, for 15 minutes) or delete it. Tap a quote to go to the message it answers. **Restore** brings back a message
  you deleted.
- **Search** (the field above the chat list) finds messages, file names and approved transcripts in every conversation
  you are in, as on the web: type two characters or more; every word counts and may be the start of
  a word. **All**, **Messages** and **Files** narrow the results, which load more as you scroll.
  Tapping a result opens the conversation at that message, highlighted, or the thread when the
  reply was not also sent to the conversation.
- **Activity** has three tabs: **Mentions** (messages that mention you, with unread ones marked),
  **Unread** (conversations with unread messages, with **Mark as read** and **Mark all as read**)
  and **Needs my reply** (direct messages, mentions and replies you have not answered, with
  **Done, no reply needed**). The lists update live.
- **Drafts.** What you type in a conversation or thread is saved on the phone at once and on the
  server shortly after (when offline, once the connection is back or the app starts again), like
  the web app's drafts, so it is still there after closing the app and shows on your other
  devices. A draft cleared or sent while offline does not come back from the server's older copy. The newer of the two wins when they differ. The chat list shows
  "Draft:" with the text.
- **Outbox.** A message sent without a connection stays on the phone ("Waiting for the
  connection") and goes out by itself when the connection is back, when the app returns to the
  foreground or starts again. It keeps its client message id, so the server stores it once. A
  message the server refused (for example, a closed conversation) shows "Not sent"; tap it to try
  again or delete it. The chat list shows how many messages are waiting.
- Drafts and unsent messages are kept in one file per server and account in the app's documents
  folder, and deleted when you sign out.

Signing in and accounts (Phase 134):

- **Continue with Google, Microsoft or Apple** and **Sign in with your organization** open the phone's browser, which
  comes back to the app (`ruentis://signed-in`) with a code for the app's own session. See
  [ADR-059](ADR.md#adr-059-signing-in-to-the-app-through-the-phones-browser).
- The app shows the providers the server has. On iPhones and iPads, Google and Microsoft need a server that offers
  [Sign in with Apple](development/configuration.md#authentication-external-sign-in) too.
- With [two-step sign-in](releases/phase-155-codes-from-an-authenticator-app.md) (Phase 155), the app asks for the code after the
  password. Turn it on or off in the web app.
- The code step has a switch to [skip the code on this phone](releases/phase-157-remembered-devices.md) for a while (Phase 157).
- **Sign in with a [passkey](releases/phase-158-passkeys.md)** opens the phone's browser as well, because a passkey belongs to the server's
  domain and the app works with many servers (Phase 158).
- When an organization [requires two-step sign-in](releases/phase-156-two-step-rules.md) (Phase 156), the app shows a reminder until
  that day. From then on it says what to do and opens the browser for it.
- **Forgot your password?** and **Create an account** open the server's pages. **Delete my account…** is in the settings.

App and server versions (Phase 135):

- The app asks the server whether they work together. When one is too old, a page says which one to update; before that, a
  notice announces it. Both work for 12 months after a release, and the app needs Ruentis 2.0 or newer. See
  [App and server versions](development/app-versions.md).

Offline and ended sessions (Phase 133):

- Without a connection, the app opens with the chat list and the newest 50 messages of the 30 chats you opened last on
  the phone.
- When the session expired or was ended on another device, the app goes to sign-in and says so. It erases the kept chats
  and opened files; drafts and unsent messages wait for the same person to sign in again.
- The kept chats are also erased after 14 days without the server, and when you sign out. See
  [ADR-058](ADR.md#adr-058-chats-kept-on-the-phone).

Notifications and settings (Phase 74):

- **Notifications.** After signing in, the app asks for permission to show notifications and
  registers the phone with the server. While the app is closed or in the background, new
  messages, mentions, support cases assigned to you or waiting, and reminders arrive as notifications, with the
  same rules as in the browser: only while you are not connected, without the message text when
  **Show message text** is off, and not during quiet hours. Tapping one opens the conversation, the
  message or the thread. A conversation's notifications replace each other instead of piling up.
- **More about notifications (Phase 138).** While the app is open it shows a banner for other chats itself, also on
  servers without push credentials. Messages have **Reply** and **Mark as read**: Android runs them in the background
  (`src/notificationTask.ts`), an iPhone opens the app. The icon shows the unread count on iPhones; on Android it is up to
  the phone. The rules for who is notified are shared with the web app, in `notificationRules.ts`.
- **Settings** (top right of the chat list) has **Notifications on this phone**, **Show message
  text**, **Quiet hours** (from and to, in the phone's time zone; saved on the server, so they also
  apply to the browser) and **Sign out**. Signing out stops notifications to the phone.
- When notifications cannot work, Settings says why: switched off for the app in the phone's
  settings (with a button to open them), the server does not notify this kind of phone, or
  the app was built without a Firebase configuration.

### Set up push notifications

Administrators choose under **Admin → Settings → Features → Notifications on phones** (Phase 126):

| Choice | For | Google and Apple learn | Audorix learns |
| --- | --- | --- | --- |
| **Audorix's push gateway** | The app from the stores | Which phone gets a notification, when, and the server's number | The same |
| **This server's own credentials** (default) | Your own build of the app | That, and the text of the notification | Nothing |
| **None** | Phones show new messages only while the app is open | Nothing | Nothing |

**With the gateway** there is nothing to set up: the server registers itself within a few seconds. The page says whether it works. The
phone gets the text from your server, so it must reach the server where the person is; elsewhere it shows "New message". Phones
register a key of their own for this; an app that is too old for it gets nothing through the gateway. See
[the push gateway](push-gateway.md). It is not running yet.

**With its own credentials** the server sends to phones directly: Firebase Cloud Messaging (FCM) for Android and the Apple Push
Notification service (APNs) for iOS. The app and the server must use the same Firebase project and Apple team. Without credentials
the server sends nothing to phones of that kind, and everything else works as before. The rest of this section is about that.

**Android (Firebase Cloud Messaging)**

1. In the [Firebase console](https://console.firebase.google.com/), create a project (Analytics
   is not needed) and add an Android app with the package name `com.ruentis.app`.
2. Download `google-services.json`. Keep it out of the repository. Build the app with it:

   ```powershell
   $env:RUENTIS_GOOGLE_SERVICES_FILE = 'C:\secrets\google-services.json'
   npx expo prebuild --platform android --clean
   ```

   Without this variable the app builds and runs, and Settings says notifications are not
   available in this version.
3. In **Project settings → Service accounts**, generate a new private key (a JSON file). Give it to
   the server as `Notifications:Fcm:ServiceAccountFile` (a path the server can read) or the
   contents as `Notifications:Fcm:ServiceAccountJson` (environment variable
   `Notifications__Fcm__ServiceAccountJson`). It is a secret.

**iOS (APNs)**

1. In the Apple Developer account, **Certificates, Identifiers & Profiles → Keys**, create a key
   with the Apple Push Notifications service enabled. Download the `.p8` file (only once) and note
   its Key ID and your Team ID.
2. Turn on the Push Notifications capability for the identifier `com.ruentis.app`.
3. Configure the server: `Notifications:Apns:KeyFile` (or the key's text in `Notifications:Apns:Key`),
   `Notifications:Apns:KeyId` and `Notifications:Apns:TeamId`. Apps installed from Xcode use the
   sandbox: build them with `RUENTIS_APNS_ENV=development` and set `Notifications:Apns:Sandbox`
   to `true` on the server they use.

`GET /api/v1/notifications/devices` lists the platforms a server can push to. See
[configuration](development/configuration.md#notifications-phase-15) for every setting.

## How it connects

The app uses the same cookie session and antiforgery token as the web app. The platform keeps the
session cookie, so a person stays signed in until they sign out or the session expires. Realtime
uses the `/hubs/chat` SignalR hub; native apps send no `Origin` header, which the hub accepts. The
server needs no changes or extra configuration for the app.

Android refuses plain `http://` servers. Use an HTTPS address, or build with
`RUENTIS_ALLOW_HTTP=1` for local development (see below).

## Develop

Requirements: Node.js 22.13 or later, JDK 17 or 21, and the Android SDK (Android Studio, or the
command-line tools with `ANDROID_HOME` set). iOS builds need a Mac with Xcode.

```powershell
cd mobile
npm install
npm run typecheck
npm test
```

On Windows, React Native's C++ build needs paths longer than 260 characters. Turn on long paths
once (as administrator) and use CMake 3.31 or later, whose ninja supports them:

```powershell
reg add HKLM\SYSTEM\CurrentControlSet\Control\FileSystem /v LongPathsEnabled /t REG_DWORD /d 1 /f
```

Install `cmake/3.31.6` with the SDK manager and add
`cmake.dir=C:/Users/<you>/AppData/Local/Android/Sdk/cmake/3.31.6` to
`mobile/android/local.properties` after each `prebuild --clean`. Without it the build stops with
"Filename longer than 260 characters". macOS and Linux need neither.

Phones in the emulator receive FCM notifications only with a Google Play system image and a
build made with `RUENTIS_GOOGLE_SERVICES_FILE` (see above).

Run it against a server on your computer, in the Android emulator or on a phone on the same network:

```powershell
$env:RUENTIS_ALLOW_HTTP = '1'
npx expo prebuild --platform android --clean
npx expo run:android
```

In the emulator, your computer is `10.0.2.2`: with the API on port 5088, enter
`http://10.0.2.2:5088` as the server address. On a phone, use your computer's LAN address.

`android/` and `ios/` are generated from [`mobile/app.config.ts`](../mobile/app.config.ts) by
`npx expo prebuild` and are not committed. Change native settings there, never in the generated
folders.

## Build an APK

```powershell
cd mobile
npx expo prebuild --platform android --clean
cd android
.\gradlew assembleRelease
```

The APK is `mobile/android/app/build/outputs/apk/release/app-release.apk`. Without your own
upload key it is signed with the debug key: fine for testing (install it with
`adb install` or by opening it on the phone), not for the Play Store. For a signed store build, see
[Release the mobile app](mobile-release.md). CI builds the same APK and
keeps it as the `ruentis-android-apk` artifact for 14 days.

## iOS

CI builds the iOS app for the simulator, unsigned, on macOS. To run it on a device or publish it,
build on a Mac with an Apple developer account (`npx expo run:ios --device`). The **Mobile
release** workflow signs it and uploads it to TestFlight: see
[Release the mobile app](mobile-release.md).

## Identifiers

- Android package and iOS bundle identifier: `com.ruentis.app`.
- Deep link scheme: `ruentis://`.
- App version: `1.3.0` (`version` in `app.config.ts` and `package.json`). The build number comes from
  `RUENTIS_BUILD_NUMBER`.
