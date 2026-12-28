# Phase 154: Upgrade check on real installations

Installations written by older versions keep working after the upgrade to the version that becomes 2.0. This was the
last phase before the release.

## Installations written by older versions

No real installation uses every connection, so two older versions each set up a complete one with made-up data: 1.2.1,
and the last version before the renaming. The upgraded server then has to go on with what they stored.

| Area | What works after the upgrade | 1.2.1 | Before the renaming |
| --- | --- | --- | --- |
| Sign-ins | Browsers stay signed in, passwords fit | Yes | Yes |
| Chats | History and files open, the push key is the same | Yes | Yes |
| Domains | Proven domains stay proven; a DNS record requested before the upgrade is accepted after it | Yes | Yes |
| Single sign-on | A new colleague signs in and joins; the stored client secret is used | Yes | Yes |
| Website chat | An open chat goes on, the website's signing secret fits, only allowed websites may embed it | Yes | Yes |
| Support email | An answer to an old email joins its case | Yes | Yes |
| Webhooks, service accounts | Deliveries are signed with the same secret, keys work | - | Yes |
| Tickets | Status updates arrive; a ticket whose answer got lost is found, not created twice | - | Yes |
| Company drives, file storage | No new sign-in; new files go to the same folder | - | Yes |
| AI key, exports, imports | The stored key is used, old exports open, nothing is imported twice | - | Yes |
| Sign in with Apple | Deleting the account still tells Apple | - | Yes |

"-" means that 1.2.1 did not have the feature. These checks are now part of the integration tests, so every later
version is checked too ([testing](../development/testing.md)).

## Copies of real databases

Three copies were upgraded: two states of our development installation (from 25 and 49 of today's 73 database
updates, each with about 800 people and 35,000 history entries) and the 1.2.1 demo. The originals were only read.

- Each upgrade took 8 to 13 seconds.
- Every row of every table, except the search index, was compared before and after. Nothing was lost or changed. The one column that is gone held
  a cache of translations and was empty.
- Signing in, chat lists, history, search, sending and stored files work, and the secrets of all 42 website chats can
  still be read.

## Found and fixed

**"Database is locked" on SQLite.** A database restored with `VACUUM INTO` loses its write-ahead log. A request could
then fail while something else was reading. `migrate`, which runs with every upgrade, now turns the log on again.
PostgreSQL is not affected.

## Not checked

- The real services: Microsoft, Zendesk, Apple and identity providers were simulated.
- These connections on PostgreSQL. The upgrade drill in Phase 153 upgraded a PostgreSQL installation from 1.2.1, with
  29 checks, but not every connection in the table.
- An installation of a customer. The release candidate runs on our own installation first.
