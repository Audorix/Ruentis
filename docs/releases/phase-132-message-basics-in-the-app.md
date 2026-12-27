# Phase 132: Message basics in the app

The mobile app gets what the web already had for single messages: answer with a quote, forward, copy, edit and delete.
Press and hold a message to see what you can do with it.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## What is new

- **Reply:** answers with a quote. A bar above the text field shows what you are answering, and **✕** removes it. The
  quote belongs to the draft, so a reply begun on the web continues in the app and the other way round.
- **Quotes are shown:** an answer shows the name and the beginning of the message it answers. Tap the quote to go there,
  also when it is much older.
- **Forward:** choose a conversation, find it by name, and add a comment if you like. The copy shows "Forwarded from"
  with the name of the person who wrote it.
- **Copy text:** copies the text as you see it. When the translation is shown, that is the translation.
- **Edit:** your own messages, for 15 minutes after sending. What you were writing before is back afterwards.
- **Delete:** your own messages, after a question. Owners and administrators can delete messages of others in groups and
  channels. A message you deleted shows **Restore** as long as the installation keeps it (30 days unless changed).

## Details

- An answer written without a connection keeps its quote and is sent later. If the quoted message is deleted meanwhile,
  the answer is sent without the quote.
- Quotes of people you blocked show "Message from a person you blocked", also above the text field.
- Website conversations cannot be forwarded, and nothing can be forwarded into them. Archived channels are not offered.
- Inside a thread there is no **Reply**, as on the web: everything there answers the same message.
- When it is too late to edit a message, the web and the app now say so instead of showing a general error.

## Upgrading

- Nothing changes on the server: no migration, no settings, no new API.
- The app uses one new package, `expo-clipboard`, which contains native code. It needs a **new app build**.

## Known limits

- The app offers **Edit** for 15 minutes, which is the default. If the installation set another time, the server's time
  still counts: a shorter one leads to a message that it is too late, and a longer one is only used by the API.
- One message at a time can be forwarded.
- Editing, deleting and forwarding need a connection.

## To check on real phones

1. Long press on a message on a small Android phone and on an iPhone: all actions can be reached, and the list scrolls.
2. **Reply** and **Edit** open the keyboard after the menu has closed.
3. **Delete** asks first; on an iPhone the question appears after the menu has closed.
4. **Copy text**, then paste into another app.
5. **Forward** with the keyboard open: the list, the comment and the button stay visible.
6. Tap a quote of a much older message.
7. TalkBack and VoiceOver: the quote, the bar above the text field and "Text copied." are read out.
