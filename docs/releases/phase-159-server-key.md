# Phase 159: Keys kept apart from the data

Saved secrets, such as those for single sign-on, company drives, webhooks and AI, were already encrypted, but the keys that open them
were readable in the same database. A **server key**, a small file outside the database, now encrypts those keys.

How to set it up, change it, use it with several servers and recover: **[The server key](../server-key.md)**.

## What changes

- With `KeyProtection:KeyFile` set, the server protects the stored keys at its next start. Sign-ins and secrets stay.
- Without it everything works as before, and the log reminds the operator at each start.
- When the key file is missing or wrong, the server and `migrate` refuse to start and change nothing. Otherwise the server would
  quietly make new keys, which signs everyone out.
- `verify-restore` reports `server_key_missing` for a copy without its key.
- New commands: `create-server-key [file]` and `delete-unreadable-keys [yes]`.
- `docker/compose.production.yaml` has a place for the file. An existing `.env.production` keeps working unchanged.

## Upgrading

There is no database change and nothing is required. Setting up the server key is recommended. Read
[what to do about old backups](../server-key.md#after-setting-it-up-on-an-existing-installation).

## Known limits

- Someone who controls the running server can read the key file and everything else. It protects copies: of the database, of a
  disk without the key file, and of backups.
- The settings file still contains the database and email passwords as text. [Encrypted backups](phase-160-encrypted-backups.md) cover it (Phase 160).
- Messages are not encrypted by it. Files on the server's own disk are, since [Phase 161](phase-161-encrypted-files.md).
- Whether a server key is in use is shown under **Admin → Protection** since [Phase 162](phase-162-protection.md).

## For developers

- `DataKeyGuard` runs before Data Protection reads its keys: at the start, and in `migrate`, `grant-role` and `turn-off-two-step`.
  See [ADR-064](../ADR.md#adr-064-a-server-key-file-for-the-data-protection-keys).
- The full name of `ServerKeyXmlDecryptor` is stored with every key. Never rename or move it. `ServerKeyTests` checks the name and the
  format with fixed values that were calculated with other software.
- After protecting or moving keys, a new Data Protection key is made that starts after two days, so that every server knows it by then.
