# Phase 146: Tablets, accessibility and crash reports

The mobile app uses the room on a tablet, works better with screen readers and large text, and can report a crash to your
own server when the person agrees. See [ADR-061](../ADR.md#adr-061-crash-reports-of-the-mobile-app) for the decisions.

> **Not tried on a real phone or tablet yet.** The checks to make are at the end of this page.

## Tablets and unfolded phones

- The chats stay on the left, and what you open appears beside them. The open chat is marked in the list.
- Settings, contacts and other pages keep a readable width, and menus no longer stretch across the whole screen.
- The app now turns with the device, on phones too. Until now it stayed upright, which leaves out people whose phone or tablet
  is fixed to a stand or a wheelchair.

## Screen readers

- In a message with files, links, a quote or a translation, each part can be reached on its own. On iPhones the message was one
  element before, so VoiceOver could not open what was in it. The last line of such a message opens its menu.
- Without a long press: **Message actions** is offered as an action of the message.
- A new message in the open chat is read out, with the name of its author. Messages of people you blocked are not.
- A chat in the list says its name, whether messages are unread, the last message and the time.
- Switches say what they switch, section titles are headings, and notices and errors are read out on iPhones too.

## Large text and colours

- Buttons above the chats move to the next line, and menu entries take several lines instead of being cut off.
- Links and buttons are at least 44 points high.
- Your own messages have a darker background in dark mode and in private chats, because the small text on them was hard to read.
  Text now has a contrast of at least 4.5 to 1 on every background.

## Crash reports

- When the app closed unexpectedly, it asks at the next start whether to send a report to your Knock Twice server. **Show the
  report** shows all of it first. Nothing is sent before the person answers.
- **Remember my answer** always or never sends from then on. **Settings → Crash reports** changes it.
- A page that cannot be shown now leads to an explanation with **Open Knock Twice again**, instead of closing the app.
- A report has the error, its place in the app's code, the kind of page (such as `/conversations/[id]`, not which chat), the
  phone's model and system version, and the app's version. Quoted text, web and email addresses, ids and long numbers are
  removed on the phone. The server does not store who sent it.
- Administrators see the reports under **Admin**, on the overview, once there is one. The same crash is listed once, with a count.
  **Download reports** saves them as a file to pass on to Audorix; nothing goes there by itself. A crash is deleted 90 days after
  its last report, or at once with **Delete**.

## Upgrading

There is one migration, `Phase146AppCrashes`, which adds a table. There is nothing to set. The app has no new packages.
Deleting reports needs the permission `installation.manage`; reading them needs `installation.read`.

## Known limits

- Crashes in the phone's own code, outside the app's JavaScript, are not caught. Google and Apple report those to the app's
  publisher from people who agreed to it in the phone's settings.
- One crash is kept on the phone, the latest. A crash before signing in is asked about after signing in.
- An error text can take any form, so the removal of private details is a safeguard, not a guarantee. That is why the person can
  read the report first.
- The iPhone and iPad part was not run: there was no Mac.
- Tried in an Android emulator, at phone and tablet size, upright and on its side, with the largest text and in dark mode. The
  screen readers themselves were not run; the names and roles they read were checked.
- Page titles in Android's own title bar do not grow with the text size.
- Private chats on the web still have the lighter background that the app no longer uses.

## For developers

- `src/crashHandler.ts` starts first, in `index.ts`. `src/crashLog.ts` holds the rules and `src/Crashes.tsx` the pages.
- `src/wide.tsx` decides when the chats stand beside a page. `ConversationList` no longer needs a page of its own.
- `src/__tests__/accessibility-test.js` fails when a control has no role or name, or a colour has too little contrast.
- API: `POST /api/v1/app-crashes`, and `/api/v1/admin/app-crashes`. See the [API guide](../api/README.md#crash-reports-of-the-mobile-app).
- To turn the places of a report into lines of the source, keep the source map of each store build: see
  [Read a crash report](../mobile-release.md#read-a-crash-report).

## To check on real devices

1. A tablet, upright and on its side: open chats, a thread, a photo and Settings; go back from each.
2. A phone on its side, with a camera cut-out.
3. TalkBack and VoiceOver: read the list, open a chat, play a voice note in a message, open a message's menu, send a message.
4. The largest text size in the phone's settings: the chat list, a chat, a message's menu and Settings.
