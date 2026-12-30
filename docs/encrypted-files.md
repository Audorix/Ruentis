# Encrypted files

Files that people upload, such as documents, pictures and voice messages, are encrypted where they are stored. Someone who copies the
disk or the data folder cannot open them.

Who encrypts them depends on where your files are (`Storage:Provider`):

| Files are stored | Encrypted by | What you do |
| --- | --- | --- |
| On the server's own disk (`Local`, the default) | Ruentis | [Set up the server key](server-key.md#set-it-up). Nothing else |
| In S3 or a similar service | The service | [Check that it does](#s3-and-similar-services) |
| In Azure Blob Storage | Azure, always | Nothing |
| On a [company drive](releases/phase-83-company-storage.md) | Microsoft or Google | Nothing here |

> **Without the server key nobody can open the files**, and we cannot help. Keep a second copy of the key file in a safe place,
> apart from the backups.

## On the server's own disk

As soon as the server has a server key:

- **new files** are encrypted when they are stored;
- **existing files** are encrypted in the background, one after another. People can keep working, and every file stays available.

Look for this line in the log:

```text
All 1234 stored file(s) are encrypted with the server key 0a47c71b06074470 (1234 converted now).
```

To do it at once instead of in the background, for example before a backup:

```sh
dotnet Audorix.Ruentis.Api.dll protect-files
docker compose -f docker/compose.production.yaml --env-file docker/.env.production run --rm migrate protect-files     # Docker
```

You need free disk space for a second copy of your largest file.

**Then delete old backups** as soon as you no longer need them: the files in them are not encrypted. A disk can also keep remains of
the old files for some time. If that matters to you, encrypt the disk too, or move the installation to a new one.

## Change the server key

Follow [Change the key](server-key.md#change-the-key), with one addition: **keep `PreviousKeyFile` until the log says that all files are
encrypted with the new key.** If you remove it too early, the files that are left cannot be opened. Nothing is lost: put the old key
file back as `PreviousKeyFile` and restart.

Backups need the server key that was in use when they were made. A backup from the middle of a change needs both.

## S3 and similar services

AWS S3 encrypts everything by itself. Some services that you run yourself do so only after you set it up.

- **Test it** under **Admin → Providers → Storage → Test without saving**. If the service does not say whether it encrypts files, the
  result tells you. The server also asks once after each start and writes the answer to its log.
- **Insist on it** with this setting. The service is then asked to encrypt every upload, and an upload it does not confirm is refused:

| `Storage:S3:ServerSideEncryption` | Meaning |
| --- | --- |
| `None` (default) | The bucket's own setting decides |
| `AES256` | Encrypt with keys the service manages |
| `aws:kms` | Encrypt with AWS KMS. `Storage:S3:KmsKeyId` names the key; empty means the default key. The access key also needs `kms:GenerateDataKey` and `kms:Decrypt` |

It applies to new uploads. For existing files, use your service's own tools.

## Several servers that share a folder

Update **all** servers to this version first, and set the key on all of them before you restart the first one. Until a server is
restarted, it cannot open files that another one has already encrypted, so do not wait long between restarts.

## Going back to an earlier version

Earlier versions cannot open encrypted files. Before you go back, take the encryption off:

1. Stop the server. Leave `KeyProtection:KeyFile` empty and set `KeyProtection:PreviousKeyFile` to the key file.
2. Run `protect-files` and wait for `No stored file is encrypted any more`.
3. Start the earlier version without either setting.

## When something is wrong

| Message in the log | What to do |
| --- | --- |
| `… stored file(s) need the server key …` | Set `KeyProtection:PreviousKeyFile` to the key file with that identifier |
| `… could not be converted and are as before` | Usually a damaged file or missing write access. The lines above name the files. The server tries again every hour |
| `The storage service … does not say whether it encrypts files` | Check your service's settings, or set `ServerSideEncryption` |
| `S3 did not encrypt the upload` | The service does not support what `ServerSideEncryption` asks for |

[`verify-restore`](backup-restore.md#checking-a-restored-copy) opens every file of a restored copy. It reports `server_key_missing` with
the identifier when a key is missing, and `files_changed` for damaged files.

## What it does not cover

- Someone who controls the running server can read the files, because the server can.
- While a file is being uploaded, checked or imported, it is in the system's temporary folder for a moment, not encrypted.
- Messages, names of files and everything else in the database. Encrypt the disk for that.
