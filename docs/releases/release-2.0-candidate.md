# Release candidate 2.0.0-rc.1

Tested on 29 December 2026 with images built from commit `5759865`. The images are not on Docker Hub. They were
built again from `f71dc35`, with the web app compressed (see below), and passed both quick start checks again. The change
to the support chats came after that and is checked in the browser.

They were built a third time from `643d04e`, with the choice of the database in the quick start and the new administration.
The upgrade test from 1.2.1 and both quick start checks passed again on the same day. The integration tests run on
GitHub for every commit.

## Results

| Check | Result |
| --- | --- |
| Integration tests on SQLite and PostgreSQL 18 | 407 pass, 5 skipped (two need Redis, two need several servers, one only writes test data) |
| Upgrade from 1.2.1 on PostgreSQL, and back to 1.2.1 after a failed upgrade (`scripts/upgrade-drill.ps1`) | 29 checks pass |
| New installation with the quick start: setup wizard, sign-in, messages | Pass, no errors in the log |
| Quick start upgraded from 1.2.1: still signed in, history, files, website chat on the same website, old and new script names | Pass, ready after 19 seconds |
| Installations written by older versions, and copies of three real databases | Pass ([Phase 154](phase-154-upgrade-check.md)) |
| Web app in English and Spanish, opened page by page | No missing texts |

## Changed because of these checks

- **The web app was too big for its limit.** Pages and dialogs outside the chat now load when they are opened: 178 kB
  compressed at the start instead of 214, with a limit of 180.
- **The Docker image sent the web app uncompressed**, in 1.2.1 too. It now compresses the app's own files. Answers of the API
  stay uncompressed, because compressing answers with secrets can leak them.
- **Support chats side by side stay readable in a low window.** With three or four open, almost no messages were visible in
  a window 850 pixels high. The chats now keep a minimum height and the area scrolls.
- **The README shows the candidate**, with new pictures.
- **New installations keep 1.2.1 until 2.0 is released.** The release script no longer writes a candidate into the quick start.
- **The API reference** describes the current server again: 410 operations instead of 232.

## Open before 2.0

- The candidate on our own installation, after a backup.
- The legal review of the copyright notice.
- The website online, with its privacy texts approved. On 29 December 2026 both domains show "Coming Soon"; the package for
  the server is built and tested under IIS.
- Docker Hub: the repositories `audorix/ruentis-api` and `-web` exist and are empty. Open: permission to upload under both
  image names, and the first upload.

## Good to know

On Docker Desktop for Windows, some connections through a published port break when the server closes them after each
answer. It happened with 1.2.1 and with the candidate alike, and not inside the containers. Browsers keep connections open.
