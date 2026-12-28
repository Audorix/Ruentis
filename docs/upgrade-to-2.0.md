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

Under both names you get the same image. You can upgrade to 2.0 first and change the image names on another day, as long
as it is before 3.0. Images that are already published stay where they are.

## What must stay the same

These names hold your data. They keep the old product name on purpose, and nobody but you sees them:

- **The Compose project name**: `knocktwice` in the quick start, `chatx` in production. Docker puts it in front of
  the volume names. Under another name Ruentis starts with new, empty volumes and shows the setup wizard. Your data is
  then still in the old volumes: change the name back and start again.
- **The volumes**, for example `knocktwice_data`, `chatx_postgres-data` and `chatx_api-data`.
- **The database name and user** `chatx`, and the settings file `chatx.settings.json`.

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

2. If `docker/.env.production` sets `CHATX_API_IMAGE` and `CHATX_WEB_IMAGE`, change both lines:

   ```text
   CHATX_API_IMAGE=audorix/ruentis-api:2.0.0
   CHATX_WEB_IMAGE=audorix/ruentis-web:2.0.0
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

## If something goes wrong

- **The setup wizard appears, and everything seems to be gone.** The project name or the volumes changed. Stop, put the
  old name back and start again.
- **"manifest unknown" or "pull access denied".** The name or version is misspelled. Versions before 2.0 exist
  only under the old names.
- **You want to go back to 1.2.1.** Stop Ruentis, [restore the backup](backup-restore.md) and start the old
  images. 1.2.1 is not made to work with the upgraded database.
