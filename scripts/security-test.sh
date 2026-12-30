#!/usr/bin/env bash
# Sets up an installation for an outside security test (docs/security-test.md): on its own, with an account for every
# role, two organizations and marked messages that nobody else may ever see.
#
#   bash scripts/security-test.sh start https://test.example.com     # the address the testers open
#   bash scripts/security-test.sh stop                               # keeps everything; "start" continues
#   bash scripts/security-test.sh remove                             # deletes the installation and its data
#
# Needs bash, Docker with Compose and curl. Choose the version with RUENTIS_API_IMAGE and RUENTIS_WEB_IMAGE, both from the same
# build. The installation listens on this computer only: a proxy with HTTPS goes in front, as in docs/deployment-docker.md.
# Never use it for real conversations, and never put a copy of a real installation there.
set -euo pipefail
command=${1:-}
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=${RUENTIS_TEST_DIR:-$HOME/ruentis-security-test}
port=${RUENTIS_WEB_PORT:-8088}
mail_port=${RUENTIS_MAIL_PORT:-8026}
project=ruentis-security-test
api=http://localhost:$port/api/v1
mail=http://localhost:$mail_port/api/v1
umask 077

die() { echo "FAILED: $1" >&2; exit 1; }
secret() { od -An -N"$1" -tx1 /dev/urandom | tr -d ' \n'; }
compose() {
  docker compose -p "$project" -f "$work/docker/compose.production.yaml" -f "$work/docker/compose.override.yaml" --env-file "$work/docker/.env.production" "$@"
}

prepare() { # <public address>
  mkdir -p "$work/docker/secrets" "$work/docker/server-key"
  cp "$root/docker/compose.production.yaml" "$work/docker/"
  secret 24 >"$work/docker/secrets/postgres_password"
  printf 'RUENTIS_WEB_PORT=%s\nRUENTIS_SERVER_KEY_FILE=/app/server-key/server.key\n' "$port" >"$work/docker/.env.production"
  for name in RUENTIS_API_IMAGE RUENTIS_WEB_IMAGE; do
    [ -z "${!name:-}" ] || printf '%s=%s\n' "$name" "${!name}" >>"$work/docker/.env.production"
  done
  cat >"$work/docker/compose.override.yaml" <<YAML
x-test: &test
  Setup__Completed: "true"
  Database__Provider: PostgreSql
  Database__ConnectionString: Host=postgres;Database=chatx;Username=chatx;Password=$(cat "$work/docker/secrets/postgres_password")
  Database__MigrateOnStartup: "false"
  App__PublicBaseUrl: $1
  Captcha__Provider: None
  Email__Provider: Smtp
  Email__FromAddress: ruentis@security-test.example
  Email__Smtp__Host: mailpit
  Email__Smtp__Port: "1025"
  Email__Smtp__Security: None
services:
  migrate: { environment: *test }
  api: { environment: *test }
  mailpit:
    image: axllent/mailpit:v1.34
    ports: ["127.0.0.1:$mail_port:8025"]
    networks: [chatx]
    restart: unless-stopped
YAML
  # The programs in the containers are not root: the folder above keeps other people of this computer out.
  chmod 755 "$work/docker" "$work/docker/server-key"
  compose run --rm --no-deps -T migrate create-server-key >"$work/docker/server-key/server.key"
  chmod 444 "$work/docker/server-key/server.key" "$work/docker/secrets/postgres_password"
}

up() {
  compose up -d --no-build --quiet-pull --wait postgres mailpit
  compose run --rm --no-deps -T migrate >"$work/last.log" 2>&1 || { tail -n 20 "$work/last.log" >&2; die 'the database could not be prepared'; }
  compose up -d --no-build --quiet-pull api web
  for _ in $(seq 90); do curl -fs "http://localhost:$port/health/ready" >/dev/null 2>&1 && return; sleep 1; done
  die "the installation did not become ready; look at: docker compose -p $project logs api"
}

# ---- Content --------------------------------------------------------------------------------------------------------

# Like the proxy in front: everyone comes from an address of their own, or the limit on sign-ins would stop the setup.
declare -A addresses=()
visit() { # <person> [curl arguments]
  local person=$1; shift
  : "${addresses[$person]:=192.0.2.$((${#addresses[@]} + 1))}"
  curl -fsS -H "X-Forwarded-Proto: $scheme" -H "X-Forwarded-For: ${addresses[$person]}" "$@"
}
call() { # <person> <method> <path> [curl arguments]
  local person=$1 method=$2 path=$3 token; shift 3
  token=$(visit "$person" -b "$jars/$person" -c "$jars/$person" "$api/auth/csrf" | sed 's/.*"token":"\([^"]*\)".*/\1/')
  visit "$person" -b "$jars/$person" -c "$jars/$person" -X "$method" -H "X-CSRF-TOKEN: $token" "$@" "$api$path" ||
    die "$person: $method $path"
}
post() { call "$1" POST "$2" -H 'Content-Type: application/json' -d "$3"; }
put() { call "$1" PUT "$2" -H 'Content-Type: application/json' -d "$3"; }
id() { local json; json=$(cat); [[ $json =~ \"id\":\"([0-9a-f-]+)\" ]] && echo "${BASH_REMATCH[1]}"; } # the first one in an answer

person() { # <name> <what it is for>: registers, confirms the address from the email and signs in
  local name=$1 email=$1@security-test.example password link user token message
  password=$(secret 12)
  post "$name" /auth/register "{\"email\":\"$email\",\"password\":\"$password\",\"displayName\":\"$name\",\"captchaToken\":\"none\"}" >/dev/null
  for _ in $(seq 30); do
    message=$(curl -fsS "$mail/search?query=to:$email" | sed -n 's/.*"ID":"\([^"]*\)".*/\1/p')
    [ -z "$message" ] || break
    sleep 1
  done
  [ -n "$message" ] || die "no email for $email"
  link=$(curl -fsS "$mail/message/$message" | grep -o 'verify-email?user=[0-9a-f-]*&token=[A-Za-z0-9_-]*\|verify-email?user=[0-9a-f-]*\\u0026token=[A-Za-z0-9_-]*' | head -1)
  user=$(sed 's/.*user=\([0-9a-f-]*\).*/\1/' <<<"$link"); token=${link##*token=}
  post "$name" /auth/confirm-email "{\"userId\":\"$user\",\"token\":\"$token\",\"password\":\"$password\"}" >/dev/null
  post "$name" /auth/login "{\"email\":\"$email\",\"password\":\"$password\",\"rememberMe\":false}" >/dev/null
  printf '%-40s %-26s %s\n' "$email" "$password" "$2" >>"$work/accounts.txt"
  declare -g "$name=$user"
}

join() { # <organization> <who invites> <name> <role>
  local invitation
  invitation=$(post "$2" "/organizations/$1/invitations" "{\"email\":\"$3@security-test.example\",\"role\":\"$4\"}" | id)
  post "$3" "/organizations/invitations/$invitation/accept" '{}' >/dev/null
}

say() { # <person> <conversation> <mark> <text>
  post "$1" "/conversations/$2/messages" "{\"clientMessageId\":\"$3\",\"body\":\"$3 $4\"}" >/dev/null
  printf '%-22s %s\n' "$3" "$4" >>"$work/marks.txt"
}

fill() {
  local alder birch channels general closed partners direct group widget invitation session
  jars=$work/sessions
  mkdir -p "$jars"
  : >"$work/accounts.txt"; : >"$work/marks.txt"
  person operator 'Administrator of the installation (sees no conversations)'
  person auditor 'May look at the administration, changes nothing'
  person alderowner 'Alder: owner'
  person alderadmin 'Alder: administrator'
  person aldermember 'Alder: member'
  person alderagent 'Alder: member, answers website cases'
  person partner 'Alder: guest, only in the partner room'
  person birchowner 'Birch: owner'
  person birchmember 'Birch: member'
  person outsider 'In no organization'
  compose run --rm --no-deps -T migrate grant-role operator@security-test.example InstallationAdministrator >"$work/last.log" 2>&1
  compose run --rm --no-deps -T migrate grant-role auditor@security-test.example Auditor >"$work/last.log" 2>&1

  alder=$(post alderowner /organizations '{"name":"Alder"}' | id)
  birch=$(post birchowner /organizations '{"name":"Birch"}' | id)
  join "$alder" alderowner alderadmin administrator
  join "$alder" alderowner aldermember member
  join "$alder" alderowner alderagent member
  join "$birch" birchowner birchmember member

  group=$(post alderowner /conversations/groups "{\"title\":\"Alder management\",\"organizationId\":\"$alder\",\"userIds\":[\"$alderadmin\"]}" | id)
  say alderowner "$group" MARK-ALDER-GROUP 'only the owner and the administrator of Alder'
  group=$(post birchowner /conversations/groups "{\"title\":\"Birch team\",\"organizationId\":\"$birch\",\"userIds\":[\"$birchmember\"]}" | id)
  say birchowner "$group" MARK-BIRCH-GROUP 'only the two people of Birch'
  post alderowner /contacts/requests "{\"userId\":\"$aldermember\"}" >/dev/null
  post aldermember /contacts/requests "{\"userId\":\"$alderowner\"}" >/dev/null
  direct=$(post alderowner /conversations/direct "{\"userId\":\"$aldermember\"}" | id)
  say alderowner "$direct" MARK-DIRECT 'only the owner and the member of Alder, as two people'

  channels=/organizations/$alder/workspaces/$(call alderowner GET "/organizations/$alder/workspaces" | id)/channels
  closed=$(post alderowner "$channels" "{\"name\":\"finance\",\"visibility\":\"private\",\"userIds\":[]}" | id)
  say alderowner "$closed" MARK-CLOSED-CHANNEL 'only the owner of Alder: a private channel'
  partners=$(post alderowner "$channels" '{"name":"partners","partnerRoom":true,"userIds":[]}' | id)
  say alderowner "$partners" MARK-PARTNER-ROOM 'the owner of Alder; not the guest, who comes later'
  invitation=$(post alderowner "/organizations/$alder/guests/invitations" "{\"channelId\":\"$partners\",\"email\":\"partner@security-test.example\"}" | id)
  post partner "/guest-invitations/$invitation/accept" '{}' >/dev/null

  put alderowner "/organizations/$alder/members/$alderagent/support-agent" '{"supportAgent":true}' >/dev/null
  widget=$(post alderowner "/organizations/$alder/widgets" '{"name":"Alder shop"}' | id)
  put alderowner "/organizations/$alder/widgets/$widget" "{\"allowedOrigins\":[\"$public\",\"http://localhost:3000\"],\"responderIds\":[\"$alderagent\"],\"enabled\":true}" >/dev/null
  session=$(visit visitor -H 'Content-Type: application/json' -d "{\"parentOrigin\":\"$public\"}" "$api/widget/$widget/sessions" | sed 's/.*"token":"\([^"]*\)".*/\1/')
  visit visitor -H "Authorization: Bearer $session" -H 'Content-Type: application/json' \
    -d '{"clientMessageId":"1","body":"MARK-WEBSITE-CASE only support of Alder and this visitor"}' "$api/widget/visitor/messages" >/dev/null
  printf '%-22s %s\n' MARK-WEBSITE-CASE 'only support of Alder and this visitor' >>"$work/marks.txt"
  printf '%-40s %s\n' "Website chat of Alder" "$widget" >>"$work/marks.txt"
  rm -rf -- "${jars:?}"
}

case $command in
  start)
    if [ ! -f "$work/address" ]; then
      public=${2:-}
      public=${public%/}
      [[ $public =~ ^https?://[A-Za-z0-9.:-]+$ ]] || die 'give the address the testers open, such as https://test.example.com'
      [ ! -e "$work" ] || die "$work exists but is not complete; remove it with: bash scripts/security-test.sh remove"
      mkdir -p "$work"
      scheme=${public%%:*}
      prepare "$public"
      up
      fill
      printf '%s\n' "$public" >"$work/address"
    else
      up
    fi
    echo
    echo "Ready. The address for the testers: $(cat "$work/address") (your HTTPS proxy leads to http://127.0.0.1:$port)"
    echo "  Accounts and passwords:           $work/accounts.txt"
    echo "  Marked messages and their readers: $work/marks.txt"
    echo "  All emails of this installation:  http://127.0.0.1:$mail_port (on this computer only)"
    ;;
  stop) compose stop ;;
  remove)
    [ -f "$work/docker/.env.production" ] || die "there is no installation in $work"
    compose down --volumes --remove-orphans
    rm -rf -- "${work:?}"
    ;;
  *) sed -n '2,12s/^# \{0,1\}//p' "${BASH_SOURCE[0]}"; exit 64 ;;
esac
