# Push gateway

Google and Apple accept notifications for an app only from the company that published it. Ruentis is published once, by Audorix, but runs on
the servers of many companies. The **push gateway** closes that gap: a small program that Audorix runs and that passes notifications on.

> **Not running yet.** The program is built (Phase 125), and servers and the app can use it (Phase 126). Until Audorix runs it, phones get
> notifications only from [servers with their own credentials](mobile.md#set-up-push-notifications).

## For administrators

Choose **Admin → Settings → Features → Notifications on phones → Audorix's push gateway**. Your server registers itself; nothing else
is needed. It must be allowed to open `https://push.ruentis.app`. The page shows whether it works, when it last sent something, and how many
phones are registered. With another choice, your server signs off at the gateway, which then forgets it.

## What it learns

| | Gateway | Google or Apple |
| --- | --- | --- |
| The phone's token | Passes it on; keeps only a fingerprint (SHA-256) | Yes |
| An id for the notification and the number of the server | Passes them on; does not keep the id | Yes |
| When a server notifies how many phones | A total for each day | The time of each notification |
| Text, names, conversations, unread counts | **Never** | **Never** |

The phone asks its own server what the notification is about. A phone that cannot do that in time shows "New message": for example
when your server can be reached only in the office. When a message was deleted meanwhile, Android shows nothing and an iPhone "New message".
When a phone uses several servers through the gateway (Phase 128), the gateway, Google and Apple can tell that it is the same phone.
The gateway sees the address of the server that calls it, and uses it only in memory to limit new registrations.
It forgets phones and figures after 90 days, a server that never sent anything after 30 days, and one that stopped after a year.
Blocked servers stay.

## For developers: the interface

HTTPS and JSON. Errors have a `code`, as in the [Ruentis API](api/README.md). Every address except the first needs `Authorization: Bearer <key>`.

| | |
| --- | --- |
| `POST /v1/servers` | Registers a server: `201` with `{ serverId, key }`. The key is shown once. |
| `GET /v1/servers/me` | `{ serverId, createdAtUtc, platforms, phones, phoneLimit, sentToday, sentPerDay }`. `phoneLimit` is `null` without a limit. |
| `POST /v1/servers/me/key` | A new key; the old one stops at once. |
| `DELETE /v1/servers/me` | Forgets the server with its phones and figures. |
| `POST /v1/notifications` | Sends 1 to 100 notifications. |

```json
{ "notifications": [ { "platform": "android", "token": "…", "id": "f3Zk0Qm8Vb", "expiresInSeconds": 3600 } ] }
```

- `platform` is `android` or `ios`. `expiresInSeconds` is optional, up to 28 days; `0` tries once.
- `id` has 8 to 64 letters, digits, `-` or `_`. **Choose a random one**: it must say nothing to Google, Apple or Audorix.

The answer has one result for each notification, in the same order: `{ "results": [ { "outcome": "delivered" } ] }`.

| `outcome` | What to do |
| --- | --- |
| `delivered` | Google or Apple took it. |
| `gone` | The app is no longer on that phone. Forget the token. |
| `failed` | Google or Apple did not take it now. Try later, but keep the phone. |
| `not_available` | The gateway cannot reach this kind of phone at the moment. |
| `phone_limit` | The server has as many phones as it may have. Phones that already count keep working. |
| `too_many` | This phone got too many in a minute. |
| `invalid` | Platform, token, id or time is wrong. |

`401 key_invalid`: register again. `403 server_blocked`: Audorix blocked the server. `429` with `Retry-After`: `too_many_notifications`,
`daily_limit` or `too_many_registrations`.

**Do not repeat a request that got no answer** without a new thought: the phones may have got the notifications already.

## For Audorix: running it

One gateway is enough, and there must be only one: limits are counted in its memory and its rows are in one SQLite file.

1. Get the Firebase service account and the Apple key, as in [Notifications on phones](mobile.md). Keep them out of the repository.
2. Put them into `docker/secrets/push-gateway` as `firebase.json` and `apns.p8`, and the two Apple numbers into `docker/push-gateway.env`.
   The program runs as user 1654 and must be able to read the files. The top of
   [`compose.push-gateway.yaml`](../docker/compose.push-gateway.yaml) shows the exact names.
3. Start it with `docker compose -f docker/compose.push-gateway.yaml up -d --build`. It listens on `127.0.0.1:8085`.
4. Let an HTTPS proxy on the same computer forward `push.ruentis.app` to it. With Caddy:

   ```text
   push.ruentis.app {
       reverse_proxy 127.0.0.1:8085
   }
   ```

   Turn off access logs there, or shorten how long you keep them: they contain the addresses of the companies' servers.
5. Watch `https://push.ruentis.app/health`. It answers `{"status":"ok"}`.

**Back up** the volume `data`. If it is lost, every server has to register again and the count of phones starts again; no message is lost.

### Servers

```text
docker compose -f docker/compose.push-gateway.yaml exec gateway dotnet Audorix.Ruentis.PushGateway.dll servers
```

lists the servers with their phones and today's notifications. In the same way:

- `block <server>` and `unblock <server>`: a blocked server can send nothing.
- `limit <server> <phones|none|default>`: its own limit of phones, no limit, or the general one.

### Settings

| Setting | Default | |
| --- | --- | --- |
| `Gateway:DatabasePath` | `data/push-gateway.db` | The SQLite file. |
| `Gateway:AllowRegistration` | `true` | `false` takes no new servers. |
| `Gateway:RegistrationsPerAddressPerDay` | 20 | New servers from one address. |
| `Gateway:NotificationsPerMinute` | 3000 | For each server. |
| `Gateway:NotificationsPerDay` | 200000 | For each server, from midnight UTC. |
| `Gateway:NotificationsPerPhonePerMinute` | 120 | To one phone, from all servers together. |
| `Gateway:PhoneLimit` | none | Phones of each server. A phone counts while it got a notification in the last 30 days. |
| `Gateway:TrustedProxies` | none | Proxies whose `X-Forwarded-For` is believed. Without the right one, all companies share one address and the limit for registrations. |
| `Notifications:Fcm`, `Notifications:Apns` | none | As on a [server with its own credentials](development/configuration.md). |

**Before it opens:** decide the limit of phones for free use and tell everybody, so that nobody loses notifications later without warning
([plans](../ROADMAP.md#plans-candidate)).
