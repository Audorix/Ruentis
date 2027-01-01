# Phase 96: AI assistants in conversations

A [bot](../bots.md) whose messages an AI writes can be marked as an AI assistant. It has the label **AI** everywhere and works only in the
workspaces, channels, groups and support that administrators chose for it.
See [ADR-087](../ADR.md#adr-087-an-ai-assistant-is-a-bot-with-a-label-and-chosen-places) for the decisions.

## What is new

- **Organization → Settings → Bots and AI assistants:** tick **An AI writes its messages** and choose where it may work. Nothing is chosen
  at first. The list shows the places of each assistant.
- **Limits:** it can be added only to chosen places. When a place is taken away, it can neither read nor write there from that moment, and
  leaves the group or channel.
- **Support:** it reads support cases and writes internal notes for the team. It cannot write to customers.
- **Label:** "AI" instead of "Bot" on the web, in the mobile app and in exports, now also beside the author of an internal note.
- **Audit log:** creating, changing, pausing, resuming and withdrawing have the places of an AI assistant. Adding any bot to a conversation
  is a new entry, "Bot added to a conversation".

A bot you already have can become an AI assistant with **Change**. It then has the label also on earlier messages and leaves every place
that was not chosen. This cannot be undone.

## API

- `POST /api/v1/organizations/{id}/bots` and `PUT …/{botId}` take `ai: { groups, support, workspaceIds, channelIds }`, or `null` for an
  ordinary bot. The list has `ai` with the names of the places; a name is `null` when you may not see it.
- `GET …/bots/places` lists what an administrator can choose.
- `GET /api/v1/conversations/{id}/bots/available` lists the bots that can be added there.
- People in answers have `ai: true` besides `bot: true`.
- For the assistant: `GET /api/v1/bot/cases`, `GET …/cases/{id}/messages` and `POST …/cases/{id}/notes`. `GET /api/v1/bot` says `ai` and
  `support`.

New error codes: `bot_not_allowed_here`, `bot_stays_ai` (409), `bot_without_support` (403), `bot_places_limit` (400).

A program that changes bots with `PUT` has to send `ai` for AI assistants; without it the answer is `bot_stays_ai`.

## Upgrading

The migration `AiParticipants` adds the table `bot_places` and three columns to `bots`. Existing bots stay as they are. The label "AI" in
the mobile app needs a new build; older ones show "Bot".

## Known limits

- Ruentis brings no assistant that answers by itself. A program does, with its own AI.
- Ruentis cannot tell whether an AI is behind a bot. Whoever creates it has to say so.
- Support is one switch for all cases of the organization.
- At most 50 workspaces and channels can be chosen for one assistant.
- That a bot leaves a conversation because its place was taken away is in the history of the conversation; the audit log has the change
  of the places.
