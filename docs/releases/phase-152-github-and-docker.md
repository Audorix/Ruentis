# Phase 152: GitHub and Docker

Ruentis gets its own addresses for the source code and the Docker images. Installations that use the old ones go on
working.

## What changed

- **Source code:** every link names `github.com/Audorix/Ruentis`. GitHub forwards the old address, for the website as well as
  for `git`.
- **Images:** version 2.0 and later are published as `audorix/ruentis-api` and `audorix/ruentis-web`. Every 2.x version is
  published as `ikemyle/knocktwice-api` and `-web` too, as the same image. That ends with 3.0, together with the other old
  names.
- **Images say what they are:** name, maker, source, version and the commit they were built from (`docker inspect`).
- **Two release scripts:** [`prepare-release.mjs`](../../scripts/prepare-release.mjs) writes a version into every file that names
  it, and [`publish-images.ps1`](../../scripts/publish-images.ps1) builds and uploads the images under both names. It
  refuses work that is not committed, a version that does not match, and an upload of images built from another commit.
- **Docker Hub pages** for the new images. The old pages say where to go. The texts and the order of a release are in
  [docker/hub](../../docker/hub/README.md).
- **Guide:** [Upgrade to 2.0](../upgrade-to-2.0.md).

## What stays until the release

- The Compose files and guides still name `ikemyle/knocktwice-…:1.2.1`, because people download the quick start from
  `master` and the new images do not exist yet. `prepare-release.mjs` changes them for the release.
- The Compose project name `knocktwice` stays for good. It is part of the name of the data volume, so under another name an
  existing installation would start empty.
- `KNOCKTWICE_PORT`, `KNOCKTWICE_MAIL_PORT` and the `CHATX_…` settings get their new names in Phase 153.

## What was checked

With images built from this state as a test version, on one computer:

- **Quick start:** 1.2.1 with an administrator and an organization, then the new Compose file. The person signs in and the
  organization is there. The same with the images under their old names.
- **Another project name** shows the setup wizard, as the guide warns. With the old name back, the data is there again.
- **PostgreSQL:** the [upgrade drill](../../scripts/upgrade-drill.ps1) from 1.2.1 passed its 29 checks, including the way back
  with the backup.
- **Release scripts:** the refusals, and the order of the uploads with a stand-in for `docker`.

Not checked: a real upload to Docker Hub, because the account did not exist yet.

## Open for the owner

- [x] **GitHub:** the repository is renamed to `Ruentis`, and the old address forwards. Never create a
      new repository called `KnockTwice` in the organization: that ends the forwarding.
- [x] **Docker Hub:** the account `audorix` exists, with the public repositories `ruentis-api` and `ruentis-web`. They were empty until 2.0.0 was uploaded on 29 December 2026.
      It is a free personal account, separate from `ikemyle`.
- [x] **Before the release:** let `ikemyle` upload to the new repositories too
      ([docker/hub](../../docker/hub/README.md#before-the-first-release)).
- [ ] **Docker Hub pages:** paste the overview texts from `docker/hub`.
- [x] **At the release:** follow [docker/hub](../../docker/hub/README.md).
