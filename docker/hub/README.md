# Docker Hub pages

The overview text shown on Docker Hub for the published images. Docker Hub does not read these
files: after changing one, paste it into the repository's *Repository overview* on Docker Hub
(or the other way round), so both stay the same.

**These texts are for version 2.0.** Until it is released, Docker Hub shows the text for 1.2.1.

| File | Docker Hub repository | Short description |
| --- | --- | --- |
| [ruentis-api.md](ruentis-api.md) | `audorix/ruentis-api` | Ruentis self-hosted chat API. Quick start: one Compose file, one command - see the overview. |
| [ruentis-web.md](ruentis-web.md) | `audorix/ruentis-web` | Ruentis web app (nginx). Quick start: one Compose file, one command - see the overview. |
| [knocktwice-api.md](knocktwice-api.md) | [ikemyle/knocktwice-api](https://hub.docker.com/r/ikemyle/knocktwice-api) | Knock Twice is now Ruentis: use audorix/ruentis-api. All 2.x versions are here too. |
| [knocktwice-web.md](knocktwice-web.md) | [ikemyle/knocktwice-web](https://hub.docker.com/r/ikemyle/knocktwice-web) | Knock Twice is now Ruentis: use audorix/ruentis-web. All 2.x versions are here too. |

Short descriptions are limited to 100 characters.

Categories: API: Networking, Message queues. Web: Networking, Web servers.

On each release, update the **Tags** list in all four files and on Docker Hub.

## Before the first release

`audorix` and `ikemyle` are separate accounts, and Docker keeps only one sign-in for Docker Hub. The upload script needs one
account that may upload under both names:

1. As `ikemyle`, add `audorix` as a collaborator to `knocktwice-api` and `knocktwice-web` on Docker Hub.
2. As `audorix`, create an access token with read and write permission. Use it as the password for `docker login`, and never
   save it in this repository.

## Publish a release

1. Set the version in all files that name it, and commit:

   ```powershell
   node scripts/prepare-release.mjs 2.0.0
   ```

   For a release candidate this changes only the version of the server. The Compose files keep the last finished release.

2. Build both images and test them. Nothing is uploaded yet:

   ```powershell
   ./scripts/publish-images.ps1 -Version 2.0.0
   ```

3. Sign in with `docker login -u audorix` and the access token, then upload:

   ```powershell
   ./scripts/publish-images.ps1 -Version 2.0.0 -Push
   ```

   This uploads the images of step 2 under the new and, until 3.0, the old names. A release candidate such as
   `2.0.0-rc.1` does not become `latest`.
4. Push the commit of step 1 only now (a release candidate may be pushed earlier). People download the quick start from `master`, so the images it names have to
   exist first.
