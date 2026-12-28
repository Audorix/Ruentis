![Ruentis: self-hosted team and customer chat](https://raw.githubusercontent.com/Audorix/Ruentis/master/docs/assets/social-preview.png)

# Ruentis API

The server for **Ruentis by Audorix**: open-source, self-hosted team and customer chat. One messaging engine serves personal chat, business communication and an embeddable website chat. Built with ASP.NET Core (.NET 10), runs on SQLite or PostgreSQL, in English and Spanish. MIT licensed, with an attribution condition: keep the "Copyright 2026 Ruentis by audorix.com" notice visible on every page.

Use it together with [`audorix/ruentis-web`](https://hub.docker.com/r/audorix/ruentis-web), which serves the web app and forwards requests to this API. Start them together with Docker Compose, not with `docker run` or the Docker Desktop **Run** button: Ruentis needs several containers working together.

## Quick start: try it on your computer

You need Docker (Docker Desktop on Windows or Mac) and one file. Nothing is built, and there is no password or settings file to prepare.

1. Download [`compose.quickstart.yaml`](https://raw.githubusercontent.com/Audorix/Ruentis/master/docker/compose.quickstart.yaml) into an empty folder.
2. In that folder, run:

   ```sh
   docker compose -f compose.quickstart.yaml up -d
   ```

3. Open http://localhost:8080 and follow the setup wizard. The setup code is in the log of the `api` container (Docker Desktop: **Containers > knocktwice > api > Logs**). For email, use host `mailpit`, port `1025`, security *None*; the emails arrive at http://localhost:8025.

This uses SQLite and is reachable only from your computer. Step-by-step guide: [Quick start with Docker](https://github.com/Audorix/Ruentis/blob/master/docs/quick-start-docker.md)

### Port already in use?

The quick start uses port `8080` (web app) and `8025` (email inbox). Choose others with `KNOCKTWICE_PORT` and `KNOCKTWICE_MAIL_PORT` when you start it, for example:

```sh
# PowerShell
$env:KNOCKTWICE_MAIL_PORT = "8026"; docker compose -f compose.quickstart.yaml up -d
# Linux or Mac
KNOCKTWICE_MAIL_PORT=8026 docker compose -f compose.quickstart.yaml up -d
```

The wizard's email settings stay host `mailpit`, port `1025`. If you change the web port, enter the new address as the wizard's **Web app address**. Details: [If a port is already in use](https://github.com/Audorix/Ruentis/blob/master/docs/quick-start-docker.md#if-a-port-is-already-in-use)

## Run it on a server

For a server use the production Compose file from the source repository (PostgreSQL, HTTPS behind a reverse proxy):

```sh
git clone https://github.com/Audorix/Ruentis.git
cd Ruentis
# follow docs/deployment-docker.md to create docker/.env.production and the database password file
docker compose -f docker/compose.production.yaml --env-file docker/.env.production pull
docker compose -f docker/compose.production.yaml --env-file docker/.env.production up -d
```

Full guide: [Deploying with Docker](https://github.com/Audorix/Ruentis/blob/master/docs/deployment-docker.md)

## About the image

- Listens on port `8080` and runs as a non-root user.
- Data (settings file, attachments, SQLite database) belongs in a volume at `/app/data`.
- The same image applies database migrations when started with the `migrate` argument.
- No secrets are built in: database, email and captcha settings come from the setup wizard or environment variables.

## Tags

- `2.0.0`: release 2.0.0, the first under the name Ruentis
- `latest`: the newest release

Use the same version for the API and web images. Versions up to 1.2.1 are only at
[`ikemyle/knocktwice-api`](https://hub.docker.com/r/ikemyle/knocktwice-api), the former name. All 2.x versions are published there too.

## Links

- Source and issues: https://github.com/Audorix/Ruentis
- Changelog: https://github.com/Audorix/Ruentis/blob/master/CHANGELOG.md
