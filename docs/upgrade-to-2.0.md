# Upgrade to 2.0

Version 2.0 is the first release under the name **Ruentis**. Until 1.2.1 the product was called Knock Twice. This guide
is about what the new name means for an installation you already run.

> 2.0 is not released yet. Until then the published images are version 1.2.1 at `ikemyle/knocktwice-api` and
> `ikemyle/knocktwice-web`, and there is nothing to do.

## What changes for you

| | Until 1.2.1 | From 2.0 | The old name |
| :-- | :-- | :-- | :-- |
| API image | `ikemyle/knocktwice-api` | `audorix/ruentis-api` | Gets every 2.x version, ends with 3.0 |
| Web image | `ikemyle/knocktwice-web` | `audorix/ruentis-web` | Gets every 2.x version, ends with 3.0 |
| Source code | `github.com/Audorix/KnockTwice` | `github.com/Audorix/Ruentis` | GitHub forwards it |
| Settings of the Compose files | `CHATX_…`, `KNOCKTWICE_PORT`, `KNOCKTWICE_MAIL_PORT` | `RUENTIS_…`, for example `RUENTIS_WEB_PORT`, `RUENTIS_PORT` | Works in 2.x, ends with 3.0 |
| Start file, without Docker | `Audorix.ChatX.Api.dll` | `Audorix.Ruentis.Api.dll` | Works in 2.x, ends with 3.0 |
| Website chat in JavaScript | `ChatXWidget` | `RuentisWidget` | Works in 2.x, ends with 3.0 |
| Secret of the inbound email provider | `X-ChatX-Inbound-Secret` | `X-Ruentis-Inbound-Secret` | Works in 2.x, ends with 3.0 |
| Header with the websites that may show the chat | `X-ChatX-Frame-Ancestors` | `X-Ruentis-Frame-Ancestors` | Both are sent in 2.x |
| Header on emails sent over SMTP | `X-ChatX-Tag` | `X-Ruentis-Tag` | Both are sent in 2.x |
| Log levels per category | `Audorix.KnockTwice` | `Audorix.Ruentis` | Works in 2.x, ends with 3.0 |

Where both names are set, the new one counts.

Under both names you get the same image. You can upgrade to 2.0 first and change the image names on another day, as long
as it is before 3.0. Images that are already published stay where they are.

## What must stay the same

These names hold your data. They keep the old product name on purpose, and nobody but you sees them:

- **The Compose project name**: `knocktwice` in the quick start, `chatx` in production. Docker puts it in front of
  the volume names. Under another name Ruentis starts with new, empty volumes and shows the setup wizard. Your data is
  then still in the old volumes: change the name back and start again.
- **The volumes**, for example `knocktwice_data`, `chatx_postgres-data` and `chatx_api-data`.
- **The database name and user** `chatx`, and the files `chatx.db` and `chatx.settings.json`.
- **The DNS record** that proves a domain, `_knocktwice-verification`. Verified domains stay verified.
- **The names of the search index and of the Redis streams**, `chatx-messages` and `knocktwice-support`.

People stay signed in, and their drafts and unsent messages in the browser stay too.

For the same reason, do not add `-v` to `docker compose down`: it deletes the volumes.

## Before you start

1. Read the [changelog](../CHANGELOG.md) for 2.0.
2. Make a [backup](backup-restore.md) of the database and the data volume. Version 2.0 changes the database, and 1.2.1
   is not made to work with it afterwards. The backup is the only way back.
3. If you use the tag `latest`, or a program that updates containers by itself, note that `ikemyle/knocktwice-api:latest`
   becomes 2.0 on the day of the release. Write `:1.2.1` instead if you want to choose the day yourself.

## Quick start

Download the new [`compose.quickstart.yaml`](https://raw.githubusercontent.com/Audorix/Ruentis/master/docker/compose.quickstart.yaml)
over the old one, in the same folder, and start it:

```powershell
docker compose -f compose.quickstart.yaml up -d
```

It names the new images, updates the database and starts with your data. If you chose other ports, set
them again as you did before.

## Server with the production Compose file

1. Let Git use the new address. The old one works too:

   ```sh
   git remote set-url origin https://github.com/Audorix/Ruentis.git
   ```

2. If `docker/.env.production` sets `CHATX_API_IMAGE` and `CHATX_WEB_IMAGE`, replace both lines:

   ```text
   RUENTIS_API_IMAGE=audorix/ruentis-api:2.0.0
   RUENTIS_WEB_IMAGE=audorix/ruentis-web:2.0.0
   ```

   If you copy images to a registry of your own, copy the new ones and write your own address here.
3. Upgrade as always:

   ```sh
   git pull
   docker compose -f docker/compose.production.yaml --env-file docker/.env.production pull
   docker compose -f docker/compose.production.yaml --env-file docker/.env.production run --rm migrate
   docker compose -f docker/compose.production.yaml --env-file docker/.env.production up -d
   ```

## Your own Compose file

Replace the two image names, and nothing else:

```yaml
image: audorix/ruentis-api:2.0.0   # was ikemyle/knocktwice-api:1.2.1
image: audorix/ruentis-web:2.0.0   # was ikemyle/knocktwice-web:1.2.1
```

Run the API image once with the argument `migrate` before you start it, and use the same version for both.

## Server without Docker

Publish the new version over the old folder as described in [Installation](installation.md#upgrading). Your service starts as
before, because the old file name still works. Before 3.0, change it in three places:

1. **The service**, for example `/etc/systemd/system/chatx.service`: `Audorix.ChatX.Api.dll` becomes
   `Audorix.Ruentis.Api.dll`. Then run `systemctl daemon-reload` and restart the service. Its own name may stay.
2. **Scripts** for backups and upgrades that call `dotnet Audorix.ChatX.Api.dll …`.
3. **nginx:** in the block for `/embed.html`, `$upstream_http_x_chatx_frame_ancestors` becomes
   `$upstream_http_x_ruentis_frame_ancestors`. If it is still the old one when 3.0 comes, the website chat stays closed.

The old files `Audorix.KnockTwice.*.dll` in the folder are no longer used. You can delete them.

## Websites with the chat

A page with only the `<script src="…/widget.js" data-widget-id="…">` line needs no change. If a page calls the chat from
JavaScript, `window.ChatXWidget` goes on working. Change it to `window.RuentisWidget` before 3.0, but only after the server is
at 2.0: version 1.2.1 does not know the new name.

## Logs

The `Category` of each log line now begins with `Audorix.Ruentis` instead of `Audorix.KnockTwice`. Change filters and alerts that
look for the old text on the day of the upgrade: this is the one name without a transition.

## If something goes wrong

- **The setup wizard appears, and everything seems to be gone.** The project name or the volumes changed. Stop, put the
  old name back and start again.
- **"manifest unknown" or "pull access denied".** The name or version is misspelled. Versions before 2.0 exist
  only under the old names.
- **You want to go back to 1.2.1.** Stop Ruentis, [restore the backup](backup-restore.md) and start the old
  images. 1.2.1 is not made to work with the upgraded database.
