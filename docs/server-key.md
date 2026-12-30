# The server key

Ruentis encrypts saved secrets, such as those for single sign-on, company drives, webhooks, tickets and AI. The keys that open
them are in the same database, so a copy of the database is enough to read them.

The **server key** closes that gap. It is a small file outside the database that encrypts those keys. Without the file, a copied
database or backup does not reveal the secrets.

It also encrypts the [files that people upload](encrypted-files.md), if they are stored on the server's own disk.

It is optional but recommended for every server. Messages, contacts and settings in the database are not encrypted by it.

> **Do not lose this file.** Without it the server does not start, and nobody can recover the secrets or the files. Keep a second copy in a
> safe place, such as your company's password manager, and **not** next to the backups of the database.

## Set it up

New and existing installations do the same. Nobody is signed out and no secret has to be entered again.

**Without Docker**

1. Make a backup as usual.
2. Make the key file, outside the server's folder. `create-server-key` never overwrites a file.

   ```sh
   cd /opt/chatx/api
   sudo dotnet Audorix.Ruentis.Api.dll create-server-key /etc/ruentis/server.key
   sudo chown www-data /etc/ruentis/server.key    # the account that runs the server
   sudo chmod 400 /etc/ruentis/server.key
   ```

3. Tell the server where it is, for example with an environment variable: `KeyProtection__KeyFile=/etc/ruentis/server.key`.
4. Keep the second copy of the file.
5. Restart the server. The log says how many keys are protected now, and later that all stored files are encrypted.

**With Docker** (`docker/compose.production.yaml`)

```sh
mkdir -p docker/server-key
sudo sh -c 'umask 077; openssl rand -base64 32 > docker/server-key/server.key'
sudo chown 1654 docker/server-key/server.key    # the account inside the container
```

Set `RUENTIS_SERVER_KEY_FILE=/app/server-key/server.key` in `docker/.env.production`, keep the second copy, and run `up -d`.

The commands of the server, such as `migrate` and `verify-restore`, need the same setting as the server.

## After setting it up on an existing installation

Copies made **before** still open without the server key.

- **Delete old backups** as soon as you no longer need them.
- **Could someone else have a copy of one?** Then wait two days, until the server uses a new inner key, and replace:
  - the client secrets of single sign-on, company drives and Zendesk, and the keys of AI providers: make new ones there, and enter
    them in Ruentis;
  - the signing secrets of webhooks and website chat: make new ones in Ruentis, and enter them on the other side;
  - passwords: ask people to change them, which also signs out their other devices, and to set up two-step sign-in again.

SQLite overwrites the old text, and PostgreSQL rewrites the table. PostgreSQL's archived log (WAL) and snapshots of the disk keep
old copies like a backup does.

## Change the key

Do this when someone who should not have it may have seen the file, or as often as your rules ask for.

1. Make a new file with another name.
2. Set `KeyProtection:KeyFile` to the new file and `KeyProtection:PreviousKeyFile` to the old one
   (Docker: `RUENTIS_SERVER_KEY_FILE` and `RUENTIS_PREVIOUS_SERVER_KEY_FILE`).
3. Restart, and look for "protected with the server key" in the log.
4. Wait until the log says `All … stored file(s) are encrypted with the server key …`, or run
   [`protect-files`](encrypted-files.md#on-the-servers-own-disk) to do it at once. Then remove `PreviousKeyFile`.
5. **Keep the old file** for as long as you keep backups made with it. Write down which backups need it.

If someone may have both the old key and a copy of the database, also replace the secrets as described above.

## Several servers

All servers that share a database need the same key file.

1. Put the file on every server and change the setting on every server.
2. Then restart them one after another, without a long break. A server that was not restarted keeps working for some hours, but not
   for good.

When changing the key, set both files on every server before the first restart.

## Backup and restore

- Back up the key file **separately** from the database, once each time it changes. [Encrypted backups](encrypted-backups.md) leave it out.
- To restore, put back the database and the key file that was in use then, and set `KeyProtection:KeyFile`.
- [`verify-restore`](backup-restore.md#checking-a-restored-copy) checks that the key fits. Without it, it reports
  `server_key_missing` with the identifier of the key that is needed. The log shows that identifier at setup too; it reveals
  nothing about the key.

## When the server does not start

| Message | What to do |
| --- | --- |
| `The server key is missing` | The database needs another key file than the one configured, or none is configured. Put the right one back. Nothing was changed |
| `does not exist` or `is a folder` | Check the path. In Docker, a folder appears when the file was not there at the first start: remove the empty folder and put the file there |
| `cannot be read` | Give the account that runs the server read access |
| `is not a key file` | The file is damaged or something else. Use your second copy |

### The key is lost for good

Look for the second copy first, also in old configuration backups. If there is none, stop the server and run this **with a new key
file set, or without one**:

```sh
dotnet Audorix.Ruentis.Api.dll delete-unreadable-keys        # says what would be deleted
dotnet Audorix.Ruentis.Api.dll delete-unreadable-keys yes
```

Messages, accounts and passwords stay. **Files on the server's own disk that were encrypted with the lost key cannot be opened any more.**
Keep them in case the key turns up: set it as `PreviousKeyFile` then. After the command:

- everyone signs in again;
- enter the saved secrets again (the list above), connect company drives again, and make new signing secrets;
- people turn on browser notifications again;
- codes from an authenticator app no longer work. Run `turn-off-two-step <email>` for an administrator, who then resets the others
  under **Admin → Users**. Passkeys keep working.

## Going back to an earlier version

Versions before this one cannot read protected keys or encrypted files. Restore the backup made before, or take the protection off
first: leave `KeyProtection:KeyFile` empty, set `KeyProtection:PreviousKeyFile` to the key file, and run
[`protect-files`](encrypted-files.md#going-back-to-an-earlier-version) with this version.
