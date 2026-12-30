#!/usr/bin/env bash
# Makes an encrypted backup of a Ruentis server: database, files and settings. Guide: docs/encrypted-backups.md
#
#   bash scripts/backup.sh docker      # docker/compose.production.yaml
#   bash scripts/backup.sh postgres    # without Docker, PostgreSQL (pg_dump uses PGHOST, PGUSER, PGDATABASE and ~/.pgpass)
#   bash scripts/backup.sh sqlite      # without Docker, SQLite
#
# Settings, as environment variables:
#   RUENTIS_BACKUP_RECIPIENTS  file with the public key(s) of "age" (default /etc/ruentis/backup-recipients.txt)
#   RUENTIS_BACKUP_DIR         where the backups go (default /var/backups/ruentis)
#   RUENTIS_BACKUP_KEEP_DAYS   delete backups of this script that are older; 0 keeps all (default 30)
#   RUENTIS_API_DIR            without Docker: the server's folder (default /opt/chatx/api)
#   RUENTIS_DATA_DIR           without Docker: its data (default $RUENTIS_API_DIR/App_Data)
#   RUENTIS_SQLITE_FILE        the SQLite database (default $RUENTIS_DATA_DIR/chatx.db)
#   RUENTIS_BACKUP_REPORT      0: do not tell the server how it went (default 1)
#   COMPOSE_FILE, RUENTIS_COMPOSE_ENV_FILE   with Docker: other files than the usual ones
#
# This machine only has the public key, so it cannot open the backups it makes. The server key is not in them:
# keep its copy elsewhere (docs/server-key.md).
set -euo pipefail
umask 077

mode=${1:-}
case "$mode" in docker | postgres | sqlite) ;; *) echo "Usage: $0 docker|postgres|sqlite" >&2; exit 64 ;; esac

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
recipients=${RUENTIS_BACKUP_RECIPIENTS:-/etc/ruentis/backup-recipients.txt}
target=${RUENTIS_BACKUP_DIR:-/var/backups/ruentis}
keep=${RUENTIS_BACKUP_KEEP_DAYS:-30}
api=${RUENTIS_API_DIR:-/opt/chatx/api}
data=${RUENTIS_DATA_DIR:-$api/App_Data}
sqlite=${RUENTIS_SQLITE_FILE:-$data/chatx.db}
if [ -z "${COMPOSE_FILE:-}" ]; then
  COMPOSE_FILE=$root/docker/compose.production.yaml
  own=$root/docker/compose.override.production.yaml # The name from docs/deployment-docker.md.
  [ ! -e "$own" ] || COMPOSE_FILE=$COMPOSE_FILE:$own
fi
export COMPOSE_FILE
compose_env=${RUENTIS_COMPOSE_ENV_FILE:-$root/docker/.env.production}

name=ruentis-$(date -u +%Y-%m-%dT%H%M%SZ)
work=$target/.$name.unfinished
done_=0

compose() { docker compose --env-file "$compose_env" "$@"; }

report() {
  [ "${RUENTIS_BACKUP_REPORT:-1}" = 1 ] || return 0
  if [ "$mode" = docker ]; then
    compose run --rm --no-deps -T migrate report-backup "$@" </dev/null >/dev/null
  else
    (cd "$api" && dotnet Audorix.Ruentis.Api.dll report-backup "$@" >/dev/null)
  fi || echo "The result could not be reported to the server." >&2
}

finish() {
  local status=$?
  rm -rf -- "${work:?}"
  if [ "$done_" -ne 1 ]; then
    echo "The backup failed." >&2
    report failed all "The backup script stopped. See its output."
    [ "$status" -ne 0 ] || status=1
  fi
  exit "$status"
}

# Encrypts what comes in. Nothing is written to the disk unencrypted.
seal() { age --encrypt --recipients-file "$recipients" --output "$work/$1.age"; }

# A file that changes while it is read gives tar's status 1. That is no error here: only logs and the like do.
readonly pack='tar --create --gzip --file - --warning=no-file-changed --warning=no-file-removed "$@"; [ $? -le 1 ]'

command -v age >/dev/null || { echo "Install 'age' first, for example: sudo apt install age" >&2; exit 2; }
[ -r "$recipients" ] || { echo "There is no public key in $recipients. See docs/encrypted-backups.md" >&2; exit 2; }
if grep -q 'AGE-SECRET-KEY' "$recipients"; then
  echo "$recipients contains the private key. Only the line that starts with 'age1' belongs on this machine." >&2
  exit 2
fi
case "$keep" in '' | *[!0-9]*) echo "RUENTIS_BACKUP_KEEP_DAYS must be a number of days." >&2; exit 2 ;; esac

trap finish EXIT
mkdir -p "$work"

# The database first: files that arrive later are only extra, but a file that is missing would be a gap.
case "$mode" in
  docker)
    compose exec -T postgres pg_dump -U chatx -d chatx --format=custom </dev/null | seal database.dump
    # The API image has tar, and sees exactly the data of this installation.
    compose run --rm --no-deps -T --entrypoint sh migrate -c "$pack" pack --directory /app/data . </dev/null | seal data.tgz
    settings=()
    for file in "$compose_env" "$root"/docker/secrets "$root"/docker/compose.override*.yaml; do
      [ -e "$file" ] && settings+=("${file#/}")
    done
    sh -c "$pack" pack --directory / -- "${settings[@]}" | seal settings.tgz
    ;;
  postgres)
    pg_dump --format=custom --no-password | seal database.dump
    sh -c "$pack" pack --directory "$data" . | seal data.tgz
    ;;
  sqlite)
    [ -f "$sqlite" ] || { echo "There is no database at $sqlite." >&2; exit 2; }
    # SQLite can only copy itself safely into a file. It stays next to the database, which is no less protected.
    copy=$(mktemp -d "$(dirname "$sqlite")/.backup.XXXXXX")
    trap 'rm -rf -- "${copy:?}"; finish' EXIT
    sqlite3 "$sqlite" ".timeout 30000" ".backup '$copy/chatx.db'"
    seal database.db <"$copy/chatx.db"
    rm -rf -- "${copy:?}"
    sh -c "$pack" pack --directory "$data" --exclude "./$(basename "$sqlite")*" --exclude './.backup.*' . | seal data.tgz
    ;;
esac

(cd "$work" && sha256sum -- *.age >SHA256SUMS)
mv -- "$work" "$target/$name"
done_=1
echo "Backup: $target/$name"
report ok all "Encrypted backup" encrypted

# Only folders with the exact name this script gives, and only after a good backup.
if [ "$keep" -gt 0 ]; then
  find "$target" -mindepth 1 -maxdepth 1 -type d -name 'ruentis-[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T[0-9][0-9][0-9][0-9][0-9][0-9]Z' \
    ! -name "$name" -mtime "+$keep" -exec rm -rf -- {} +
fi
