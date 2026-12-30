# Phase 160: Encrypted backups

A ready-made script backs up the database, files and settings and encrypts them, so that a lost or stolen backup cannot be read.
The key that opens the backups is not on the server.

How to set it up, restore and check: **[Encrypted backups](../encrypted-backups.md)**.

## What is new

- `scripts/backup.sh` for Docker, PostgreSQL and SQLite. It encrypts with [age](https://github.com/FiloSottile/age), reports the result
  to the administration, and deletes its own old backups after 30 days.
- `scripts/backup-drill.sh` practises the whole way on throwaway data: installation with a server key, backup, restore elsewhere, and
  the check with and without the keys.
- `verify-restore` works with both: it needs the opened backup and the [server key](../server-key.md), and says when the key is missing.

## Upgrading

Nothing changes by itself. The server, the database and your present backups stay as they are. Unencrypted backups made before stay
readable, so delete them when you no longer need them.

## Known limits

- The script runs on Linux. On Windows, encrypt your backup files with `age` yourself.
- Files in S3 or Azure and on company drives are not in the backup.
- Copying the backups to another place is up to you.
- The quick start for trying Ruentis has no backup script.

## For developers

See [ADR-065](../ADR.md#adr-065-backups-encrypted-with-age-to-a-public-key). The drill:
`IMAGE=audorix/ruentis-api:… bash scripts/backup-drill.sh`, on Linux with Docker and age.
