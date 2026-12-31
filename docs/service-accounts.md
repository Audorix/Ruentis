# Service accounts

A service account lets another system use Ruentis with a key of its own, without a person's account. It can read support cases, post in channels
you choose, or both. It never gets more than you allow.

## Which one do I need?

| The other system should | Use |
|---|---|
| Post in one channel, and nobody wants to program | A [secret address](incoming-messages.md) of that channel |
| Post in several channels with one key, and know that nothing is posted twice | A service account |
| Read support cases | A service account |
| Read and answer messages in chats and channels | A [bot](bots.md) |

## Set it up

Owners and administrators of an organization do this under **Organization → Settings → Connections to other systems**.

1. Enter a name, for example "Shop". It is shown as the sender and cannot be changed later.
2. Choose what it may read: cases only, cases and their messages, or no support cases.
3. Under **May post in**, choose channels. You see only channels that you manage.
4. Choose how long the key is valid, then **Create service account**, and copy the key. It is shown only once.

**Channels** next to an account changes later where it may post. This takes effect at once. An organization can have 20 service accounts, and
each can post in up to 50 channels. If somebody else chose a channel that you may not see, you see only that there is one. You can keep it or
take it away.

## Post a message

Every request carries the key in the header `Authorization: Bearer ktsa_…`.

```bash
curl -H "Authorization: Bearer $KEY" https://chat.example.org/api/v1/integration/channels

curl -H "Authorization: Bearer $KEY" -H "Content-Type: application/json" \
  -d '{"text": "New order 1042", "clientMessageId": "order-1042"}' \
  https://chat.example.org/api/v1/integration/channels/<id>/messages
```

The first request lists the channels where the account may post, with their ids. An id stays the same when the channel gets another name.

- `text` can use the same formatting as other messages and has at most 4000 characters.
- `clientMessageId` is optional: an id of your own, up to 64 characters. If you got no answer, send the same request again. Ruentis returns the
  first message instead of posting it twice.

| Answer | Meaning |
|---|---|
| 201 | Posted |
| 200 | It was posted before with this `clientMessageId`; this is that message |
| 400 | The text is empty or too long, or the `clientMessageId` is too long |
| 401 | The key is wrong, expired or replaced |
| 404 `channel_not_found` | The account may not post there, or there is no such channel |
| 409 `channel_archived` | The channel is archived |
| 409 `idempotency_conflict` | This `clientMessageId` was used with another text |
| 429 | Too many messages. Try again after a minute |

Reading cases is described in the [Phase 85 record](releases/phase-85-integrations.md).

## What people see

- The name of the account, and the mark "automatic" next to the time. It is not in the member list.
- Its messages count as unread and notify like others. `@everyone` and names in them stay plain text.
- Channel managers can delete its messages. Nobody can edit them.

## Who can stop it

- **Managers of a channel** see the accounts that may post there on the channel's details page, and can choose **Stop**. The account's other
  channels stay. Only an administrator can allow it again.
- **Owners and administrators** make a new key, which ends the old one at once, or remove the account. Messages already posted stay.

The audit log records who created or removed an account, made a new key or changed its channels. An account keeps working when the person who
made it leaves.

## For operators

`Integrations:IncomingMessagesPerMinute` limits the messages of each account (60 per minute). `Integrations:RequestsPerMinute` limits all
requests from one address (300 per minute). See the [configuration](development/configuration.md).
