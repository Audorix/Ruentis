# Phase 170: Bots

A program can have its own account and take part in chosen conversations. The [guide](../bots.md) has the steps and an example,
[ADR-073](../ADR.md#adr-073-bots-are-marked-accounts-that-ask-for-their-messages) the decisions.

## In short

- Administrators of an organization create a bot and decide whether managers may add it and whether members may chat with it directly.
- It reads only where it was added, from then on. The server checks this at every request, and again at the moment a message is posted.
- Pausing, removing, withdrawing and a new key take effect at once. Earlier messages stay.
- The label **Bot** is in the chat, the lists, search and the exports. "Read by" counts people only.

## Upgrading

- New table `bots` and new column `is_bot` in `conversation_participants` (migration `Phase170Bots`). Make a backup as usual.
- New setting, optional: `Integrations:BotMessagesPerMinute` (60).
- **The mobile app shows the label only after a new build.** An older app shows a bot like a person. Install the new build before you add
  bots if people use the app.

## For developers

- `/api/v1/organizations/{id}/bots` to manage them, `POST /api/v1/conversations/{id}/bots` to add one, `/api/v1/bot` for the bot itself.
- People in answers have the new field `bot`.
- The start download of the web app was close to its limit. Error texts that only settings pages use now load with those pages.

## Known limits

- Text only: a bot cannot send or open files, react, edit or delete.
- It does not hear about edited or deleted messages.
- Bots are managed and added in the web app. In the mobile app you can chat with one and remove it.
- No website chats, personal groups or temporary private chats.
