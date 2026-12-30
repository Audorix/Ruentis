#!/usr/bin/env bash
# Practises docs/encrypted-backups.md with Docker on throwaway data: it sets up an installation with a server key, runs
# scripts/backup.sh, restores the backup into a second installation and checks it.
#
#   IMAGE=audorix/ruentis-api:dev bash scripts/backup-drill.sh
#
# Needs Linux with bash, Docker with Compose, age, curl and, for the SQLite part, sqlite3. Everything has names starting with
# "ruentis-drill-" and is removed at the end. It uses the network 172.30.0.0/24 like docker/compose.production.yaml, so it does not
# start beside a real installation made with that file.
set -euo pipefail
IMAGE=${IMAGE:?Set IMAGE to the API image to test (newer than 2.0.0)}
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d /tmp/ruentis-drill-XXXXXX)
run=$(basename "$work" | tr '[:upper:]' '[:lower:]')
password="drill horse battery $(od -An -N4 -tx4 /dev/urandom | tr -d ' ')"
checks=0

ok() { checks=$((checks + 1)); echo "  ok  $1"; }
die() { echo "FAILED: $1" >&2; exit 1; }
fails() { if "$@" >"$work/last.log" 2>&1; then return 1; else return 0; fi; }

# Commands for one of the two installations: live or restored.
at() {
  local where=$1; shift
  COMPOSE_PROJECT_NAME=$run-$where COMPOSE_FILE=$work/$where/docker/compose.production.yaml:$work/$where/docker/compose.override.yaml "$@"
}
compose() { local where=$1; shift; at "$where" docker compose --env-file "$work/$where/docker/.env.production" "$@"; }
backup() { at live env RUENTIS_BACKUP_RECIPIENTS="$1" RUENTIS_BACKUP_DIR="$work/backups" bash "$work/live/scripts/backup.sh" docker; }

cleanup() {
  local status=$?
  [ "$status" -eq 0 ] || { tail -n 20 "$work/last.log" 2>/dev/null; compose live logs --tail 20 api 2>/dev/null; } >&2 || true
  for where in live restored; do
    [ ! -f "$work/$where/docker/.env.production" ] || compose "$where" down --volumes --remove-orphans >/dev/null 2>&1 || true
  done
  rm -rf -- "${work:?}"
  exit "$status"
}
trap cleanup EXIT

override() {
  cat >"$1" <<YAML
x-drill: &drill
  ASPNETCORE_ENVIRONMENT: Development
  Setup__Completed: "true"
  Database__Provider: PostgreSql
  Database__ConnectionString: Host=postgres;Database=chatx;Username=chatx;Password=$2
  Database__MigrateOnStartup: "false"
  App__PublicBaseUrl: http://localhost
  Identity__AutoConfirmEmail: "true"
  Identity__RequireConfirmedEmail: "false"
  Captcha__Provider: None
services:
  migrate: { environment: *drill }
  api: { environment: *drill }
YAML
}

start() { # <where>: starts the API and sets $url
  compose "$1" up -d --no-build api >/dev/null 2>&1
  url=http://$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$(compose "$1" ps -q api)"):8080
  for _ in $(seq 60); do curl -fs "$url/health/ready" >/dev/null 2>&1 && return; sleep 1; done
  die "the API of $1 did not become ready"
}

call() { # <person> <method> <path> [curl arguments]
  local person=$1 method=$2 path=$3 token; shift 3
  token=$(curl -fsS -b "$jars/$person" -c "$jars/$person" "$url/api/v1/auth/csrf" | sed 's/.*"token":"\([^"]*\)".*/\1/')
  curl -fsS -b "$jars/$person" -c "$jars/$person" -X "$method" -H "X-CSRF-TOKEN: $token" "$@" "$url/api/v1$path"
}
post() { local person=$1 path=$2 body=$3; call "$person" POST "$path" -H 'Content-Type: application/json' -d "$body"; }
id() { sed 's/^[^{]*{"id":"\([^"]*\)".*/\1/'; }
login() { post "$1" /auth/login "{\"email\":\"$1@drill.test\",\"password\":\"$password\",\"rememberMe\":false}" >/dev/null; }

echo "==> Backup drill in $work"
jars=$work/cookies-live
mkdir -p "$jars" "$work/live/docker/secrets" "$work/live/docker/server-key" "$work/live/scripts"
cp "$root/docker/compose.production.yaml" "$work/live/docker/"
cp "$root/scripts/backup.sh" "$work/live/scripts/"
database_password=$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')
printf '%s' "$database_password" >"$work/live/docker/secrets/postgres_password"
override "$work/live/docker/compose.override.yaml" "$database_password"
printf 'RUENTIS_API_IMAGE=%s\nRUENTIS_SERVER_KEY_FILE=/app/server-key/server.key\n' "$IMAGE" >"$work/live/docker/.env.production"
docker run --rm "$IMAGE" create-server-key >"$work/live/docker/server-key/server.key"
chmod 755 "$work" "$work/live" "$work/live/docker" "$work/live/docker/server-key"
chmod 444 "$work/live/docker/server-key/server.key" "$work/live/docker/secrets/postgres_password"
# The private key would be made and kept on another computer.
age-keygen -o "$work/private.txt" 2>/dev/null
age-keygen -y "$work/private.txt" >"$work/recipients.txt"

compose live up -d --no-build --wait postgres >"$work/last.log" 2>&1
compose live run --rm --no-deps -T migrate >"$work/last.log" 2>&1
start live
for person in ana ben; do
  post "$person" /auth/register "{\"email\":\"$person@drill.test\",\"password\":\"$password\",\"displayName\":\"$person\",\"captchaToken\":\"t\"}" >/dev/null
  login "$person"
done
ana=$(call ana GET /users/me | id); ben=$(call ben GET /users/me | id)
post ana /contacts/requests "{\"userId\":\"$ben\"}" >/dev/null
post ben /contacts/requests "{\"userId\":\"$ana\"}" >/dev/null
organization=$(post ana /organizations '{"name":"Drill"}' | id)
post ana "/organizations/$organization/webhooks" '{"name":"CRM","url":"https://receiver.example/hook","events":["case.created"]}' >/dev/null
direct=$(post ana /conversations/direct "{\"userId\":\"$ben\"}" | id)
echo "Content before the backup" >"$work/file.txt"
attachment=$(call ana POST "/conversations/$direct/attachments" -F "file=@$work/file.txt;type=text/plain" | id)
post ana "/conversations/$direct/messages" "{\"clientMessageId\":\"1\",\"body\":\"Before the backup\",\"attachmentIds\":[\"$attachment\"]}" >/dev/null
compose live run --rm --no-deps -T migrate grant-role ana@drill.test InstallationAdministrator >"$work/last.log" 2>&1

backup "$work/recipients.txt"
folder=$(find "$work/backups" -mindepth 1 -maxdepth 1 -type d -name 'ruentis-*')
[ "$(cd "$folder" && LC_ALL=C ls | tr '\n' ' ')" = 'SHA256SUMS data.tgz.age database.dump.age settings.tgz.age ' ] || die "unexpected files in the backup"
(cd "$folder" && sha256sum -c SHA256SUMS >/dev/null)
for file in "$folder"/*.age; do head -c 21 "$file" | grep -q '^age-encryption.org/v1' || die "$file is not encrypted"; done
ok 'The backup has the database, files and settings, all encrypted'
login ana
call ana GET /admin/recovery | grep -q '"note":"Encrypted backup"' || die 'the backup is not shown in the administration'
ok 'The administration shows the backup'
protection=$(call ana GET /admin/protection)
for entry in 'database","state":"check","reason":"not_encrypted' 'secrets","state":"protected","reason":"server_key' 'backups","state":"protected","reason":"encrypted'; do
  grep -q "$entry" <<<"$protection" || die "the protection page does not say: $entry"
done
ok 'The protection page says the same'

age-keygen -o "$work/other.txt" 2>/dev/null
fails age --decrypt --identity "$work/other.txt" --output /dev/null "$folder/database.dump.age" || die 'another key opens the backup'
ok 'Another key does not open it'
age --decrypt --identity "$work/private.txt" "$folder/settings.tgz.age" | tar -tzf - >"$work/settings.list"
grep -q 'docker/.env.production$' "$work/settings.list" && grep -q 'docker/secrets/postgres_password$' "$work/settings.list" || die 'settings are missing'
age --decrypt --identity "$work/private.txt" "$folder/data.tgz.age" | tar -tzf - >"$work/data.list"
if cat "$work/settings.list" "$work/data.list" | grep 'server\.key'; then die 'the server key is in the backup'; fi
ok 'The settings are in it, the server key is not'
if age --decrypt --identity "$work/private.txt" "$folder/data.tgz.age" | tar -xzOf - | grep -qa 'Content before the backup'; then die 'the uploaded file is not encrypted'; fi
ok 'The uploaded file is encrypted with the server key, also inside the backup'

# What goes wrong is reported, and leaves nothing half done.
fails backup "$work/private.txt" || die 'a private key was accepted on the server'
printf 'age1notakey\n' >"$work/recipients.wrong"
fails backup "$work/recipients.wrong" || die 'a damaged public key was not noticed'
[ "$(find "$work/backups" -mindepth 1 -maxdepth 1 | wc -l)" -eq 1 ] || die 'a failed backup left files'
call ana GET /admin/recovery | grep -q '"state":"failed"' || die 'the failure is not shown'
ok 'A failed backup is reported and leaves nothing behind'

# Old backups of this script go, other folders stay.
mkdir "$work/backups/ruentis-2020-01-01T000000Z" "$work/backups/ruentis-2020-01-01-mine"
touch -t 202001010000 "$work/backups/ruentis-2020-01-01T000000Z" "$work/backups/ruentis-2020-01-01-mine"
backup "$work/recipients.txt" >"$work/last.log" 2>&1
[ ! -e "$work/backups/ruentis-2020-01-01T000000Z" ] && [ -e "$work/backups/ruentis-2020-01-01-mine" ] && [ -e "$folder" ] || die 'the wrong backups were deleted'
ok 'Only its own old backups are deleted'

# Restore, as in the guide, on "another server": only the backup, the private key and the copy of the server key.
compose live down >/dev/null 2>&1
mkdir -p "$work/restored/docker/server-key" "$work/unpacked"
chmod 755 "$work/restored" "$work/restored/docker" "$work/restored/docker/server-key"
age --decrypt --identity "$work/private.txt" "$folder/settings.tgz.age" | tar -xzf - -C "$work/unpacked"
cp -r "$work/unpacked$work/live/docker/." "$work/restored/docker/"
cp "$root/docker/compose.production.yaml" "$work/restored/docker/"
compose restored up -d --no-build --wait postgres >"$work/last.log" 2>&1
age --decrypt --identity "$work/private.txt" "$folder/database.dump.age" | compose restored exec -T postgres pg_restore -U chatx -d chatx --no-owner --exit-on-error
age --decrypt --identity "$work/private.txt" "$folder/data.tgz.age" | compose restored run --rm --no-deps -T --entrypoint tar migrate -xzf - -C /app/data 2>"$work/last.log"

sed -i 's/^RUENTIS_SERVER_KEY_FILE=.*/RUENTIS_SERVER_KEY_FILE=/' "$work/restored/docker/.env.production"
fails compose restored run --rm --no-deps -T migrate verify-restore || die 'the check passes without a server key'
grep -q server_key_missing "$work/last.log" || die 'the check does not name the missing server key'
ok 'The check says that the server key is missing'
cp "$work/live/docker/server-key/server.key" "$work/restored/docker/server-key/"
sed -i 's|^RUENTIS_SERVER_KEY_FILE=.*|RUENTIS_SERVER_KEY_FILE=/app/server-key/server.key|' "$work/restored/docker/.env.production"
compose restored run --rm --no-deps -T migrate verify-restore >"$work/last.log" 2>&1 || die 'the restored copy is not complete'
ok 'With the server key the restored copy is complete'

start restored
jars=$work/cookies-restored
mkdir "$jars"
login ben
call ben GET "/conversations/$direct/history" | grep -q 'Before the backup' || die 'the message is gone'
call ben GET "/attachments/$attachment/content" | cmp - "$work/file.txt" || die 'the file is not the same'
ok 'People sign in, and the message and its file are there'

if command -v sqlite3 >/dev/null; then
  mkdir -p "$work/sqlite/attachments"
  sqlite3 "$work/sqlite/chatx.db" "PRAGMA journal_mode = WAL; CREATE TABLE t (v); INSERT INTO t VALUES ('kept');" >/dev/null
  echo file >"$work/sqlite/attachments/one"
  RUENTIS_BACKUP_REPORT=0 RUENTIS_DATA_DIR="$work/sqlite" RUENTIS_BACKUP_RECIPIENTS="$work/recipients.txt" RUENTIS_BACKUP_DIR="$work/backups-sqlite" \
    bash "$root/scripts/backup.sh" sqlite >/dev/null
  age --decrypt --identity "$work/private.txt" "$work"/backups-sqlite/ruentis-*/database.db.age >"$work/copy.db"
  [ "$(sqlite3 "$work/copy.db" 'SELECT v FROM t')" = kept ] || die 'the SQLite copy cannot be read'
  names=$(age --decrypt --identity "$work/private.txt" "$work"/backups-sqlite/ruentis-*/data.tgz.age | tar -tzf -)
  grep -q attachments/one <<<"$names" || die 'the files are missing'
  if grep 'chatx\.db\|\.backup' <<<"$names"; then die 'the live database is among the files'; fi
  [ -z "$(find "$work/sqlite" -name '.backup.*')" ] || die 'an unencrypted copy was left behind'
  ok 'SQLite: a consistent copy, and nothing unencrypted left behind'
fi

echo "==> Backup drill passed: $checks checks"
