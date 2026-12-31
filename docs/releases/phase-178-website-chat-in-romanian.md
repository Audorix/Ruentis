# Phase 178: Website chat in Romanian

**Goal:** visitors of a Romanian website read the chat window in their own language.

## What is new

- **The chat window has Romanian**, next to English and Spanish. Choose **Română** under **Organization → Website chat → Configure →
  Language**, or leave **Visitor's browser**: people with a Romanian browser now see Romanian.
- A page can also choose it: `data-language="ro"` for `widget.js`, or `language="ro"` for the React component.
- **Answers sent by email** end with a line in the language of the customer's chat window, also in Spanish. That line was always English.
- **An assistant** gets `ro` as the language, see [assistants for the website chat](../modules.md#an-assistant-for-the-website-chat).
- **Try it yourself** shows the chat in the language you saved for visitors, not in your own.

## Also corrected

- A signed-in customer kept the language of their first visit for emails and assistants. It now follows their latest visit.

## Upgrading

Nothing to do; there is no migration. If you want Romanian visitors to keep reading English, choose **English** as the language of the chat.

## Limits

- **Only the chat window.** The app for your team, its emails and the mobile app stay in English and Spanish.
- The title, welcome message and assistant name are your own texts and are shown as you wrote them.
- An assistant answers in Romanian only if its module does.
- People who write by email, without the chat window, get the line under the answer in English.

## How it was checked

- A web test compares the texts: none is missing in Romanian, names and numbers are in the same places, and the three plural forms work.
- Tests of the settings, the chat window, an assistant and an emailed answer, on SQLite and PostgreSQL.
- In the browser with the example module: settings, a test conversation, and the chat window at phone width.
- The first download of the app did not grow. The Romanian texts load only in the chat window that needs them.

**Not checked:** nobody who speaks Romanian as their first language has read the texts yet. They address visitors formally
(*dumneavoastră*). Corrections go into `web/apps/chat-web/src/embed/locales/ro.json`.
