# Phase 161: Encrypted files

Uploaded files on the server's own disk are now encrypted with the [server key](../server-key.md). With S3 and Azure, the storage service
encrypts them, and Ruentis checks that it says so.

How it works, and what to do: **[Encrypted files](../encrypted-files.md)**.

## What is new

- With a server key, new files are encrypted at once and existing ones in the background. This includes attachments, profile pictures,
  logos, exports and imports. Opening files and seeking in videos work as before.
- `protect-files` does it at once, for example before a backup or after changing the key.
- `Storage:S3:ServerSideEncryption` and `Storage:S3:KmsKeyId` ask S3 to encrypt every upload, and refuse uploads it does not confirm.
- The storage test in the administration says when a service does not confirm encryption.
- `verify-restore` names the server key that restored files need.

## Upgrading

There is no database change. **If you already use a server key, existing files are encrypted after the upgrade**, so:

1. Make a backup first, and check that you have a second copy of the key file. From now on the files depend on it too.
2. With several servers that share a folder, update all of them without a long break.
3. To go back to an earlier version later, [take the encryption off first](../encrypted-files.md#going-back-to-an-earlier-version).

Without a server key nothing changes.

## Known limits

- Names, sizes and dates of files are not hidden: names and sizes are in the database, and an encrypted file is only slightly larger.
- Files already in S3 are not encrypted again; use the service's tools.
- **Admin → Protection** shows whether all files are encrypted since [Phase 162](phase-162-protection.md); the log shows the number.
- Not tried with a real S3 or Azure account.

## For developers

See [ADR-066](../ADR.md#adr-066-files-on-the-servers-disk-encrypted-with-the-server-key). The format is described in `EncryptedFile` and must
stay readable: `EncryptedFileTests` checks it with a file made by other software.
