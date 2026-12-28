# Phase 153: Code and technical names

The code is Ruentis now, and every name that installations and websites use got a new one next to the old one. The old ones work in
every 2.x version and end with 3.0. The list for administrators is in [Upgrade to 2.0](../upgrade-to-2.0.md), the reasons are in
ADR-062.

## What changed at once

- Solution, projects, namespaces and classes: `Audorix.KnockTwice…` and `ChatX…` became `Audorix.Ruentis…` and `Ruentis…`. The
  migrations were adapted too. The database does not change.
- The React package is `@audorix/ruentis-embed`. It was never published under the old name. It also works with
  installations before 2.0.
- Settings for developers: `RUENTIS_TEST_POSTGRES`, `RUENTIS_DEV_API_URL`, launch profile `ruentis`, workspace file
  `ruentis-web.code-workspace`.
- The categories in the log. Log levels set for the old ones still apply, but filters outside Ruentis must be changed.
- Webhooks name `Ruentis-Webhooks/1` as their sender. Webhooks are new in 2.0, so nobody depends on the old text.

## What has both names until 3.0

| New | Old |
| :-- | :-- |
| `Audorix.Ruentis.Api.dll` | `Audorix.ChatX.Api.dll`, a small program that starts the new one |
| `window.RuentisWidget` | `window.ChatXWidget`, the same object; calls queued under either name run |
| `X-Ruentis-Inbound-Secret` | `X-ChatX-Inbound-Secret` |
| `X-Ruentis-Frame-Ancestors`, `X-Ruentis-Tag` | `X-ChatX-Frame-Ancestors`, `X-ChatX-Tag`, both sent |
| `RUENTIS_…` in the Compose files | `CHATX_…`, `KNOCKTWICE_PORT`, `KNOCKTWICE_MAIL_PORT` |
| Log levels for `Audorix.Ruentis` | Log levels for `Audorix.KnockTwice` |

## What stays for good

The texts that protect saved secrets, cookies, browser storage, `chatx.db`, `chatx.settings.json`, volumes, the search index, Redis
streams, the DNS record, email thread ids, ticket references, the export format and folders on company drives. A test fails if one of
the server's is renamed.

## Checked

- Unit (535), architecture (53), web (245) and mobile (262) tests. Integration tests on SQLite: one, about demo data, ran into its
  time limit while the computer was overloaded and passed when run alone. Those that need PostgreSQL were skipped.
- `Audorix.ChatX.Api.dll` and `.exe` from a published folder, and the `.dll` in the Docker image, start the new server.
- The model of both databases is unchanged.
- The upgrade drill from the published image 1.2.1 to a new image on PostgreSQL: 29 checks.
- A quick start at 1.2.1, started with `KNOCKTWICE_PORT` and then moved to the new images: the administrator stays signed in, the
  organization is there, a website visitor signed with the secret from before gets in, and nginx allows the same websites.
- The Compose files with only old names, only new names, and both.

## For developers with an existing copy

The project folders have moved. Git moves only its own files: `App_Data`, with the local database, stays in
`src/Api/Audorix.KnockTwice.Api` and has to be moved to `src/Api/Audorix.Ruentis.Api` by hand. The old `bin` and `obj` folders can go.
