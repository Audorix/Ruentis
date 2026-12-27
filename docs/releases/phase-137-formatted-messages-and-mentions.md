# Phase 137: Formatted messages and mentions in the app

The mobile app shows messages with their formatting, as the web app does, and suggests people when you type **@**.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## What people see

- **Formatting:** bold, italic, strikethrough, code, quotes, lists and links instead of the characters that make them.
  Translations are formatted too.
- **Code blocks** keep their lines, scroll sideways and have **Copy code**.
- **Links** open in the phone's browser. Press and hold a message to find its links in the menu as well, which also helps
  with a screen reader.
- **Mentions** are highlighted, yours most of all.
- **Typing @** suggests the people in the conversation, and **@everyone** and **@here** where they are allowed. Whoever is
  mentioned is notified, as from the web. Before this phase, people mentioned by name from the app were not
  notified.
- Pins, search, Activity and quotes show the text without the formatting characters.

## Upgrading

The app needs a new build. The server and the database do not change.

## Known limits

- There are no formatting buttons in the app. People who know the characters can type them: `**bold**`, `_italic_`,
  `~~strike~~`, `` `code` ``, `- ` for a list and `> ` for a quote.
- Code has one colour; the web colours it by language.
- Changing a sent message does not mention anybody new, as on the web.
- Without a connection there are no suggestions until the conversation can be loaded.
- When somebody mentioned leaves before a waiting message is sent, the message goes out without notifying anybody by name.

## For developers

The web and mobile apps share the rules: `messageFormat.ts` finds the formatting and `mentionRules.ts` has the mention
rules, both in `web/apps/chat-web/src/shared`. Each app only draws the result.

## To check on real phones

1. Send a message with every kind of formatting from the web, and open it in the app, also in a thread and in dark mode.
2. Tap a link; press and hold a message by its text and by a link: the menu opens.
3. Scroll a long line of code sideways, and copy it.
4. Type **@** at the start, in the middle and at the end of a text, on Android and iPhone. Pick somebody: the keyboard stays
   open and the caret is behind the name. The person gets a notification.
5. Large text, and a screen reader on a message with links.
