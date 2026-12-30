# What is protected

**Admin → Protection** shows which connections and stored data of your installation are protected. Each entry has one of three states:

- **Protected**: Ruentis has seen it, or the settings enforce it.
- **Not protected**: something is missing. The entry says what to do.
- **Check yourself**: Ruentis cannot see it, or it depends on your network.

With several servers, the page describes the one that answers.

> People who run the server can always read its data, because the server can. All of this helps against copies, stolen disks and others
> on the network.

## Browsers and apps

Put a [reverse proxy with HTTPS](deployment-docker.md#3-tls-reverse-proxy) in front, and enter the `https://` address as
`App:PublicBaseUrl`. The proxy should send visitors of `http://` to `https://`; Caddy does so by itself.

## Only with HTTPS

After the first visit, browsers open your address only with HTTPS, even when somebody types or follows an `http://` link. They remember
it for 30 days after the last visit.

| `Network:HttpsOnlyDays` | Meaning |
| --- | --- |
| `30` (default) | Browsers remember it for 30 days. Up to 730 |
| `0` | Browsers forget it at the next visit |
| `-1` | Ruentis says nothing, for example because your proxy sends its own `Strict-Transport-Security` |

- **It applies to the whole domain name, on every port.** If another program on the same name only works with `http://`, set `0`, or give
  Ruentis a name of its own. Subdomains are not affected.
- It is not sent if the public address has its own port (`https://example.org:8443`), is an IP address, or is `localhost`.
- When a certificate has expired, browsers no longer offer to continue anyway. Renew certificates automatically.
- **Before you give up HTTPS**, set `0` and wait until everybody has opened Ruentis once, or 30 days.

## Connection to the database

**SQLite** is a file on the server. There is no connection to protect.

**PostgreSQL on the same computer**, also in the same Docker setup, needs no encryption, because nobody else is in that network. The
page says "Check yourself" for Docker, because Ruentis only sees a private network and cannot know who else is in it.

**PostgreSQL on another computer** should be encrypted, and Ruentis should check the certificate. Add this to
`Database:ConnectionString`, or choose **Required, and check the certificate** in the setup wizard:

```text
SSL Mode=VerifyFull
```

| `SSL Mode` | Encrypted | Another server could pose as the database |
| --- | --- | --- |
| `Disable` | no | yes |
| `Prefer` (default) | if the server offers it | yes |
| `Require` | always | yes |
| `VerifyFull` | always | **no** |

The host in the connection string must be the name in the certificate. If your provider or company uses its own certificate authority,
save the authority's certificate (PEM) on the Ruentis server and add its full path:

```text
SSL Mode=VerifyFull;Root Certificate=/etc/ruentis/database-ca.crt
```

With Docker, put the file in `docker/server-key/`; its path in the container is `/app/server-key/database-ca.crt`.

### Give your own PostgreSQL server a certificate

Create an authority and a certificate for the database server. Replace `db.example.org` with the name Ruentis uses:

```sh
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=Ruentis database CA" -keyout ca.key -out ca.crt
openssl req -newkey rsa:3072 -nodes -subj "/CN=db.example.org" -keyout server.key -out server.csr
printf 'subjectAltName=DNS:db.example.org\nextendedKeyUsage=serverAuth\n' > server.ext
openssl x509 -req -in server.csr -CA ca.crt -CAkey ca.key -CAcreateserial -days 825 -extfile server.ext -out server.crt
```

1. Copy `server.crt` and `server.key` to the database server. `server.key` must belong to the PostgreSQL account and be readable only by it
   (`chmod 600`).
2. In `postgresql.conf`, set `ssl = on`, `ssl_cert_file` and `ssl_key_file`.
3. In `pg_hba.conf`, change the line for Ruentis from `host` to `hostssl`, so that unencrypted connections are refused. Reload PostgreSQL.
4. Copy `ca.crt` to the Ruentis server, change the connection string as above, and restart Ruentis.
5. Keep `ca.key` somewhere safe and off both servers. Renew `server.crt` before it expires after 825 days.

## Connection to the email server

Choose `StartTls` or `SslOnConnect` under **Admin → Providers → Email**. With `StartTlsWhenAvailable`, somebody in the network can
prevent the encryption. Emails contain links that open accounts.

## Connection to Redis

Only with [several servers](deployment-docker.md). Add `ssl=true` to `ScaleOut:Redis`, unless only your servers are in that network.

## Saved passwords and keys

Set up the [server key](server-key.md), and keep it outside the data folder.

## Uploaded files

See [encrypted files](encrypted-files.md). They need the server key too, or a storage service that encrypts.

## Disk of the database

Messages, names and email addresses are in the database, and Ruentis does not encrypt them there: search and other functions need them.
Encrypt the disk instead. That helps when a disk is stolen, sold or returned, or when somebody copies a volume. It does not help against
somebody who is signed in to the running computer.

| Where | How |
| --- | --- |
| Cloud server | Turn on encryption for the volume. Some providers always encrypt; their documentation says so |
| Database as a service | Look for "encryption at rest". It is usually on |
| Your own Linux server | LUKS. Easiest is to choose encryption while installing Linux |
| Your own Windows server | BitLocker for the drive with the data |

What has to be on the encrypted disk:

- **PostgreSQL:** the data directory, also any tablespaces and archived write-ahead logs elsewhere.
- **SQLite:** the folder with the database file. Next to it are the `-wal` and `-shm` files, which contain messages too.
- **Docker:** the volumes, normally all of `/var/lib/docker`.
- **Everywhere:** the swap space and the system's temporary folder.

**Think about restarts.** An encrypted disk has to be unlocked when the computer starts: by hand, by a chip in the computer (TPM), or by
another server in your network. Unlocked by a chip, a stolen disk is protected but a stolen computer less so. Keep the recovery key
somewhere else, and try a restart before you rely on it.

**An existing installation** is best moved: set up an encrypted disk, stop Ruentis and the database, copy the data, change the path or
mount, start, and check. Make a [backup](backup-restore.md) first. Afterwards, erase the old disk; deleting the files is not enough.

## Backups

[`scripts/backup.sh`](encrypted-backups.md) encrypts them and says so. If you use another tool that encrypts, add `encrypted` to its
report:

```sh
dotnet Audorix.Ruentis.Api.dll report-backup ok all "nightly" encrypted
```

Ruentis believes the report; it cannot look into the backup.
