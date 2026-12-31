#!/usr/bin/env bash
# Practises an internet outage on throwaway data (docs/standby-chat.md): a complete installation in a network without any
# way out, with HTTPS from a certificate authority of its own. Checks signing in, messages, files, search and website chat,
# once with the files on the server's disk and once on an S3-compatible server. Deletes everything at the end.
#
#   bash scripts/outage-test.sh          # both
#   bash scripts/outage-test.sh local    # files on the server's disk
#   bash scripts/outage-test.sh s3       # files on an S3-compatible server
#
# Needs bash and Docker with Compose, and the internet once, to download the images. Choose the version with
# RUENTIS_API_IMAGE and RUENTIS_WEB_IMAGE, both from the same build. It does not touch other installations.
set -euo pipefail
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
case ${1:-both} in
  both) kinds='local s3' ;;
  local | s3) kinds=$1 ;;
  *) sed -n '2,12s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"; exit 64 ;;
esac
version=$(sed -n 's/.*audorix\/ruentis-api:\([0-9][^}]*\)}.*/\1/p' "$root/docker/compose.production.yaml" | head -1)
export RUENTIS_API_IMAGE=${RUENTIS_API_IMAGE:-audorix/ruentis-api:$version} RUENTIS_WEB_IMAGE=${RUENTIS_WEB_IMAGE:-audorix/ruentis-web:$version}
project=ruentis-outage-test
work=$(mktemp -d)
command -v cygpath >/dev/null && work=$(cygpath -m "$work")
export MSYS_NO_PATHCONV=1
secret() { od -An -N"$1" -tx1 /dev/urandom | tr -d ' \n'; }
compose() { docker compose -p "$project" -f "$work/compose.yaml" "$@"; }
finish() {
  local status=$?
  [ "$status" = 0 ] || compose logs --no-color api 2>/dev/null | grep -E '"Level":"(Error|Fatal)"|responded [45]' | tail -n 8 | cut -c1-600 >&2 || true
  compose --profile s3 --profile client down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -rf -- "${work:?}"
  exit "$status"
}
trap finish EXIT

database=$(secret 16) access=$(secret 10) key=$(secret 20)
cp "$root/scripts/outage-test.py" "$work/client.py"
cat >"$work/Caddyfile" <<'CADDY'
{
  skip_install_trust
}
chat.office.test {
  tls internal
  reverse_proxy web:8080
}
CADDY
cat >"$work/s3.json" <<JSON
{"identities":[{"name":"ruentis","credentials":[{"accessKey":"$access","secretKey":"$key"}],"actions":["Admin","Read","Write","List"]}]}
JSON

settings() { # <local|s3> <before|outage>
  cat <<ENV
ASPNETCORE_ENVIRONMENT=Production
Setup__Completed=true
Database__Provider=PostgreSql
Database__ConnectionString=Host=postgres;Database=ruentis;Username=ruentis;Password=$database
Database__MigrateOnStartup=false
App__PublicBaseUrl=https://chat.office.test
Network__TrustedProxies__0=172.31.251.0/24
Storage__Local__Path=/app/data/attachments
RateLimiting__AuthPermitLimit=200
Notifications__DispatchInterval=00:00:02
Email__Provider=Smtp
Email__FromAddress=ruentis@office.test
Email__Smtp__Port=1025
Email__Smtp__Security=None
ENV
  [ "$1" = local ] || cat <<ENV
Storage__Provider=S3
Storage__S3__Endpoint=http://s3:8333
Storage__S3__Bucket=ruentis
Storage__S3__AccessKeyId=$access
Storage__S3__SecretAccessKey=$key
ENV
  # Before the outage: accounts are made, and email arrives. During it: everything outside is set up, and out of reach.
  if [ "$2" = before ]; then
    printf 'Captcha__Provider=None\nEmail__Smtp__Host=mailpit\n'
  else
    cat <<ENV
Captcha__Provider=Turnstile
Captcha__Turnstile__SiteKey=outage-test
Captcha__Turnstile__SecretKey=outage-test
Authentication__Google__ClientId=outage-test
Authentication__Google__ClientSecret=outage-test
Email__Smtp__Host=smtp.example.com
ENV
  fi
}

cat >"$work/compose.yaml" <<YAML
name: $project
services:
  postgres:
    image: postgres:18-alpine
    environment: { POSTGRES_DB: ruentis, POSTGRES_USER: ruentis, POSTGRES_PASSWORD: "$database" }
    healthcheck: { test: ["CMD-SHELL", "pg_isready -U ruentis -d ruentis"], interval: 2s, timeout: 3s, retries: 40 }
  migrate:
    image: \${RUENTIS_API_IMAGE}
    command: ["migrate"]
    env_file: [api.env]
    profiles: [client]
  api:
    image: \${RUENTIS_API_IMAGE}
    env_file: [api.env]
    volumes: ["files:/app/data"]
  web:
    image: \${RUENTIS_WEB_IMAGE}
    depends_on: [api]
  proxy:
    image: caddy:2-alpine
    volumes: ["./Caddyfile:/etc/caddy/Caddyfile:ro", "authority:/data"]
    networks: { default: { aliases: [chat.office.test] } }
  mailpit:
    image: axllent/mailpit:v1.34
  s3:
    image: chrislusf/seaweedfs:latest
    command: ["server", "-dir=/data", "-s3", "-s3.config=/etc/s3.json", "-ip.bind=0.0.0.0"]
    volumes: ["./s3.json:/etc/s3.json:ro"]
    profiles: [s3]
  # Outside services as they often look during an outage: a connection starts, and then nothing ever comes.
  outside:
    image: python:3-alpine
    command: ["python", "/client.py", "silent"]
    volumes: ["./client.py:/client.py:ro"]
    networks: { default: { aliases: [smtp.example.com, challenges.cloudflare.com, fcm.googleapis.com, accounts.google.com, oauth2.googleapis.com] } }
  client:
    image: python:3-alpine
    command: ["sleep", "3600"]
    volumes: ["./client.py:/client.py:ro", "authority:/authority:ro"]
    profiles: [client]
networks:
  default:
    internal: true # no way out
    ipam: { config: [{ subnet: 172.31.251.0/24 }] }
volumes: { files: , authority: }
YAML

client() { compose exec -T client python -u /client.py "$@"; }
ready() {
  for _ in $(seq 90); do client ready >/dev/null 2>&1 && return; sleep 1; done
  echo 'FAILED: the installation did not become ready' >&2
  return 1
}

for kind in $kinds; do
  echo "== Files on $([ "$kind" = local ] && echo "the server's disk" || echo 'an S3-compatible server in the office') =="
  profiles=(--profile client)
  [ "$kind" = local ] || profiles+=(--profile s3)
  settings "$kind" before >"$work/api.env"
  compose "${profiles[@]}" pull -q --policy missing 2>/dev/null
  compose "${profiles[@]}" up -d --quiet-pull --wait postgres >/dev/null 2>&1
  compose "${profiles[@]}" run --rm --no-deps -T migrate >"$work/migrate.log" 2>&1 || { tail -n 20 "$work/migrate.log" >&2; exit 1; }
  if [ "$kind" = s3 ]; then
    compose "${profiles[@]}" up -d s3 >/dev/null 2>&1
    for _ in $(seq 60); do
      compose exec -T s3 sh -c 'echo "s3.bucket.create -name ruentis" | weed shell -master=localhost:9333' >"$work/s3.log" 2>&1 &&
        compose exec -T s3 sh -c 'echo "s3.bucket.list" | weed shell -master=localhost:9333' 2>/dev/null | grep -q ruentis && break
      sleep 1
    done
  fi
  compose "${profiles[@]}" up -d mailpit outside api web proxy client >/dev/null 2>&1
  ready
  client before
  # The server restarts during the outage, now with outside services that it cannot reach.
  settings "$kind" outage >"$work/api.env"
  compose "${profiles[@]}" stop mailpit >/dev/null 2>&1
  compose "${profiles[@]}" up -d --no-deps --force-recreate api >/dev/null 2>&1
  ready
  client outage "$kind"
  if [ "$kind" = s3 ]; then
    compose exec -T api sh -c '! ls -A /app/data/attachments 2>/dev/null | grep -q .' || { echo 'FAILED: files on the disk of the server' >&2; exit 1; }
  fi
  compose --profile s3 --profile client down --volumes >/dev/null 2>&1
done
echo 'Everything that should work without internet worked.'
