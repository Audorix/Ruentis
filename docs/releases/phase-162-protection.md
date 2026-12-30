# Phase 162: Database and connections

A new page, **Admin → Protection**, shows what is protected in an installation and what is not. Two gaps in the connections are closed.

What each entry means and what to do: **[What is protected](../protection.md)**.

## What is new

- **Protection page:** browsers, database, email, Redis, saved secrets, files, database disk and backups. Everyone with
  `installation.read` can open it.
- **Only with HTTPS:** browsers are told to open the public address only with HTTPS, for 30 days after the last visit
  (`Network:HttpsOnlyDays`).
- **Certificate of the database server:** the setup wizard offers `VerifyFull`, with a certificate file of your own. It says when a
  certificate is not trusted and when the server offers no encryption.
- **Guides** to a certificate for PostgreSQL and to disk encryption for PostgreSQL, SQLite and Docker.
- `report-backup` accepts `encrypted` as its last word. `scripts/backup.sh` uses it.

## Upgrading

There is no database change. Check two things:

- **HTTPS only is on after the upgrade** if the public address is `https://` without a port of its own. If another program on the
  same domain name still needs `http://`, set `Network__HttpsOnlyDays=0` first.
- If the connection string names a `Root Certificate` file that does not exist, the server now stops at the start and says so.

Existing database connections stay as they are. Look at the page to see whether yours should change.

## Known limits

- Ruentis cannot see disk encryption, so that entry always says "Check yourself".
- The state of files and backups is what this server found out since its start and what your backup tool reported.
- If a proxy in front already sends `Strict-Transport-Security`, browsers get it twice and use the first. Set `-1` to avoid that.

## For developers

- `GET /api/v1/admin/protection` returns codes; the web app has the texts. See
  [ADR-067](../ADR.md#adr-067-a-protection-page-that-only-claims-what-it-knows).
- `FakePostgreSqlServer` in the integration tests offers encryption with a certificate of its own, or none.
