# Messages from other systems

Monitoring, a build server, an online shop or a script can post in a channel. You give the other system a secret web address; it needs no
account and no programming. It can only post there: it reads nothing and changes nothing.

## Set it up

1. Open the channel's details page and go to **Messages from other systems**. You see it if you may manage the channel.
2. Enter a name, for example "Monitoring". It is shown as the sender and cannot be changed later.
3. Choose **Create address** and copy the address. It is shown only once.
4. Enter it in the other system, usually under "webhook" or "notifications".

A channel can have 10 addresses. Use one for each system, so that you can stop one without touching the others.

## What the other system sends

A `POST` request to the address. Many products have a type "Slack" or "incoming webhook" that sends the first form.

| Content type | Body |
|---|---|
| `application/json` | `{"text": "Backup finished"}`. Other fields are ignored. |
| `application/x-www-form-urlencoded` | `text=Backup+finished` |
| `text/plain` | The text itself |

To try it from a computer with `curl`:

```bash
curl --data-urlencode "text=Backup finished" "https://chat.example.org/api/v1/incoming/rtin_…"
```

The text can use the same formatting as other messages, such as `**bold**` and lists, and has at most 4000 characters. Slack's own extras
(blocks, attachments, buttons and links in the form `<address|text>`) are not turned into anything.

| Answer | Meaning |
|---|---|
| 204 | Posted |
| 400 | No text found, or it is empty or too long |
| 404 | The address does not exist, or was replaced or removed |
| 409 `channel_archived` | The channel is archived |
| 413 | More than 64 KB |
| 429 | Too many messages. Try again after a minute |

If the other system repeats a request because it saw no answer, the message can appear twice. A [service account](service-accounts.md) avoids
that, and posts in several channels with one key.

## What people see

- The name you chose, and the mark "automatic" next to the time. Nobody can take the message for a person's.
- It counts as unread and notifies like any other message. `@everyone` and names in it stay plain text, so people who muted the channel are not
  disturbed.
- Channel managers can delete it. Nobody can edit it.

## If the address got out

Whoever knows the address can post. Choose **New address** next to it: the old one stops at once. **Remove** stops it for good. Messages
already posted stay. The audit log records who made, replaced and removed an address.

An address keeps working when the person who made it leaves. Archiving the channel stops all of its addresses until it is restored.

## For operators

- One address takes 60 messages a minute; change it with `Integrations:IncomingMessagesPerMinute`. One client can send 300 requests a minute
  in total.
- The secret is part of the address, so keep it out of logs. Ruentis and the nginx in the web image do. A reverse proxy in front usually logs
  whole addresses; switch that off for `/api/v1/incoming/`. In nginx, copy the `location` for the app and add two lines:

  ```nginx
  location /api/v1/incoming/ {
      access_log off;
      error_log /dev/null;
      # …the same proxy lines as in "location /"
  }
  ```

- The database keeps only a hash of the secret.
