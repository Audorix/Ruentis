# Phase 177: Service accounts that may post to chosen channels

**Goal:** one key lets another system post in exactly the channels an administrator chose.

See [the guide](../service-accounts.md) and ADR-078 in the [decisions](../ADR.md).

## What is new

- **Choose the channels** of a service account when you create it, or later with **Channels**, under **Organization → Settings →
  Connections to other systems**. You can choose only channels that you manage.
- **No support cases needed.** A service account can now also be one that only posts.
- **Posting:** `GET /api/v1/integration/channels` lists the channels, `POST /api/v1/integration/channels/{id}/messages` posts. With a
  `clientMessageId`, a repeated request does not post twice.
- **Managers of a channel** see which accounts may post there and can stop them, on the channel's details page.

Messages carry the account's name and the mark "automatic", as those of secret addresses do.

## Upgrading

The migration `ServiceAccountChannels` adds one table and two columns. Existing service accounts can post nowhere until you choose a channel. In
the API, `readCases` may be left out when an account is created and is then `true`, as before.

## Limits

- 50 channels for each account and 60 messages a minute. The operator can change the second.
- Text only: no files, replies, threads or mentions. It cannot change or delete its messages. A [bot](../bots.md) can reply and use threads.
- Channels only, no groups or direct chats.
- The name cannot be changed.
- Channels are chosen in the web app, not in the mobile app.

## How it was checked

- `ServicePostingTests` on SQLite and PostgreSQL: chosen, other and unknown channels, repeated requests, archived channels, changed channels,
  managers who stop an account, removal, erasing the organization, limits, and what the key does not open.
- Web tests: choosing and changing channels, a channel the administrator cannot see, stopping an account in a channel.
- In the browser on desktop and phone width, in English and Spanish.
