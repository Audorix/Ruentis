# Encrypted backups

A backup contains every message, file and email address, and the settings file with its passwords. This guide encrypts it, so that
someone who gets the backup cannot read it.

It uses [age](https://github.com/FiloSottile/age), a small free tool with two keys:

| Key | Where it is | What it does |
| --- | --- | --- |
| **Public key** | On the server | Encrypts backups. It cannot open them, so nobody can read old backups with what is on the server |
| **Private key** | **Not** on the server: for example in your company's password manager, plus a printed copy | Opens the backups |

> **Without the private key nobody can open the backups**, and we cannot help. Keep it in two places, and try it once
> ([below](#check-a-backup)).

You need two things for a restore, kept apart from the backups: this private key and, if you use one, the
[server key](server-key.md).

## Set it up

1. **On your own computer**, install age (`winget install FiloSottile.age`, `brew install age` or `sudo apt install age`) and
   make the keys:

   ```sh
   age-keygen -o ruentis-backup-private.txt
   ```

   It shows the public key, a line that starts with `age1`. Put the file into your password manager, then delete it.

2. **On the server**, install age (`sudo apt install age`) and save the public key only:

   ```sh
   sudo mkdir -p /etc/ruentis
   echo 'age1…' | sudo tee /etc/ruentis/backup-recipients.txt
   ```

   You can add a second line with the public key of another person. Either private key then opens the backups.

3. Make the first backup with the script from this repository (`scripts/backup.sh`):

   | Your server | Command |
   | --- | --- |
   | Docker (`docker/compose.production.yaml`) | `sudo bash scripts/backup.sh docker` |
   | PostgreSQL without Docker | `sudo bash scripts/backup.sh postgres` |
   | SQLite without Docker (needs `sqlite3`) | `sudo bash scripts/backup.sh sqlite` |

   Its first lines list the settings, such as the folders. Without Docker, the script needs the same environment variables as
   the server, because it reports the result to it; `postgres` also needs `PGHOST`, `PGUSER`, `PGDATABASE` and a `~/.pgpass` file.

4. Run it every night, for example with `sudo crontab -e`:

   ```text
   15 2 * * * bash /opt/ruentis/scripts/backup.sh docker >>/var/log/ruentis-backup.log 2>&1
   ```

5. **Copy the backups to another place**, for example with `rclone` or your provider's storage. A backup on the same disk does not
   help when the disk fails.

Administrators see the last backup under **Admin → Overview**, and get an email when backups fail or stop
([how](backup-restore.md#reporting-backups)).

## What is in a backup

Each backup is a folder such as `/var/backups/ruentis/ruentis-2027-01-15T021500Z`:

| File | Contains |
| --- | --- |
| `database.dump.age` or `database.db.age` | The database (PostgreSQL or SQLite) |
| `data.tgz.age` | Uploaded files and the settings file of the setup wizard |
| `settings.tgz.age` (Docker) | `docker/.env.production`, `docker/secrets` and your own `docker/compose.override*.yaml` |
| `SHA256SUMS` | Shows whether a file was damaged on the way: `sha256sum -c SHA256SUMS` |

**Not in it:**

- the [server key](server-key.md). Keep its copy elsewhere;
- without Docker, settings outside `App_Data`, such as `appsettings.Production.json` or a systemd file. Keep a copy yourself;
- files in S3 or Azure and on company drives ([what to do](backup-restore.md#s3-compatible-storage)).

Backups older than 30 days are deleted after a good one (`RUENTIS_BACKUP_KEEP_DAYS`). The script only deletes its own folders.
While it runs, nothing is written unencrypted, except a short-lived copy of a SQLite database next to the original.

## Check a backup

Do this once now, and again a few times a year. On a computer with the private key:

```sh
age --decrypt --identity ruentis-backup-private.txt data.tgz.age | tar -tzf - | head
```

It lists the first files. Better still, restore it completely as below and run `verify-restore`.

## Restore

On a new server or an empty place, **never over the running installation**. Copy the backup, the private key and the server key
there, and delete the private key afterwards.

### With Docker

1. Get the code of the same version, unpack the settings, and look at them before you put them in place:

   ```sh
   age --decrypt --identity private.txt settings.tgz.age | tar -xzf - -C /tmp/settings
   ```

   Copy `.env.production`, `secrets` and your override files to `docker/`, and the server key to `docker/server-key/server.key`
   (readable for the [account in the container](server-key.md#set-it-up)).

2. Start only the database, then restore it and the files. `dc` stands for
   `docker compose -f docker/compose.production.yaml --env-file docker/.env.production`:

   ```sh
   dc up -d --wait postgres
   age --decrypt --identity private.txt database.dump.age | dc exec -T postgres pg_restore -U chatx -d chatx --no-owner --exit-on-error
   age --decrypt --identity private.txt data.tgz.age | dc run --rm --no-deps -T --entrypoint tar migrate -xzf - -C /app/data
   ```

3. Check the copy, then start:

   ```sh
   dc run --rm migrate                   # only does something when the backup is from an older version
   dc run --rm migrate verify-restore
   dc up -d
   ```

### Without Docker

```sh
age --decrypt --identity private.txt data.tgz.age | tar -xzf - -C /opt/chatx/api/App_Data

# PostgreSQL, into an empty database
age --decrypt --identity private.txt database.dump.age | pg_restore -h db.example.org -U chatx -d chatx --no-owner --exit-on-error
# or SQLite
age --decrypt --identity private.txt --output /opt/chatx/api/App_Data/chatx.db database.db.age

cd /opt/chatx/api
dotnet Audorix.Ruentis.Api.dll migrate
dotnet Audorix.Ruentis.Api.dll verify-restore
```

Give the files to the account that runs the server, and set `KeyProtection__KeyFile` if you use a server key.

To check a backup beside a running installation, first read
[Checking a restored copy](backup-restore.md#checking-a-restored-copy): the restored settings still name the live database.

| `verify-restore` says | Meaning |
| --- | --- |
| `The restored copy is complete` | Everything is there, and the saved secrets can be read |
| `server_key_missing` | The backup is fine, but the server key is not set or is another one |

## Change the keys

Make new keys, and replace the public key on the server. Older backups still need the old private key, so keep it until they are
deleted. Do this at once if someone may have seen the private key, and delete the backups they could have reached.

## Your own backup tool

You can keep another tool, such as restic, Borg or your provider's snapshots, if it encrypts with a key that you also keep
elsewhere. Unencrypted backups you made before stay readable: delete them when you no longer need them.
On Windows, use `age --encrypt --recipients-file … --output backup.age backup.zip`; the script needs Linux.
