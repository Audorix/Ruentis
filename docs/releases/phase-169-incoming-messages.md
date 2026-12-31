# Phase 169: Messages from other systems

Another system can post in a channel through a secret web address. The [guide](../incoming-messages.md) has the steps,
[ADR-072](../ADR.md#adr-072-other-systems-post-through-a-secret-address) the decisions.

## In short

- Channel managers create up to 10 addresses per channel, each with the name shown as the sender.
- The other system sends JSON, a form or plain text. It can post in that channel and nothing else.
- Messages carry the mark "automatic". `@everyone` in them notifies nobody extra.
- An address can be replaced or removed; the old one stops at once. Both are recorded in the audit log.

## Upgrading

- New table `incoming_addresses` and new column `automated` in `conversation_events` (migration `Phase169IncomingMessages`). Make a backup as
  usual.
- New setting, optional: `Integrations:IncomingMessagesPerMinute` (60).
- If you have your own reverse proxy, keep these addresses out of its log. The [guide](../incoming-messages.md#for-operators) shows how.
- The mobile app shows the mark only after a new build. An older app shows these messages under their name, without the mark.

## For developers

- `GET` and `POST /api/v1/channels/{id}/incoming-addresses`, `POST …/{addressId}/secret`, `DELETE …/{addressId}` for managers.
- `POST /api/v1/incoming/{secret}` needs no sign-in and no antiforgery token.
- Messages have the new field `automated`.

## Known limits

- Text only: no files, buttons, threads or Slack blocks.
- A repeated request posts the message again.
- Addresses are managed in the web app, not in the mobile app.
