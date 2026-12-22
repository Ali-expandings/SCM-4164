#!/usr/bin/env bash
# Calls the running services and checks every status code. Stops at the first unexpected answer.
#   scripts/demo-api.sh [rest] [security] [soap] [websocket]     (no argument = all four)
# Environment: REST_URL (http://localhost:8080), SOAP_URL (http://localhost:8081), JWT_KEY or .env
# WARNING: it resets the in-memory data at the start of each part.
set -euo pipefail
cd "$(dirname "$0")/.."
REST_URL="${REST_URL:-http://localhost:8080}"
SOAP_URL="${SOAP_URL:-http://localhost:8081}"
ADMIN=$(scripts/token.sh admin)
USER_TOKEN=$(scripts/token.sh user)
LIMIT=$(sed -n 's/.*"maxSeatsPerEnrolment": \([0-9]*\).*/\1/p' assignment-config.json)
tmp=$(mktemp -d)
watcher=""
trap '[ -z "$watcher" ] || kill "$watcher" 2>/dev/null || true; rm -rf "$tmp"' EXIT

# call EXPECTED_STATUS "what we show" METHOD PATH TOKEN [JSON]
call() {
  local expected="$1" title="$2" method="$3" path="$4" token="$5" json="${6:-}" status
  set -- -s -o "$tmp/body" -w '%{http_code}' -X "$method" "$REST_URL$path"
  [ -z "$token" ] || set -- "$@" -H "Authorization: Bearer $token"
  [ -z "$json" ] || set -- "$@" -H 'Content-Type: application/json' -d "$json"
  : > "$tmp/body"
  status=$(curl "$@") || true
  echo
  echo "# $title"
  echo "$method $path $json"
  echo "HTTP $status $(cat "$tmp/body")"
  check "$expected" "$status"
}
check() { [ "$1" = "$2" ] || { echo "UNEXPECTED: wanted $1, got $2"; exit 1; }; }
new_id() { sed -n 's/.*"id":"\([^"]*\)".*/\1/p' "$tmp/body"; }
body() { printf '{"teamId":"%s","resourceId":"%s","seats":%s}' "$1" "$2" "$3"; }
reset() { call 204 "Reset to the initial data" POST /api/admin/reset "$ADMIN"; }

rest() {
  echo; echo "===== REST: CRUD, validation, business rule ====="
  reset
  call 201 "Create" POST /api/enrolments "$ADMIN" "$(body TEAM-A 4164-R1 3)"
  local id; id=$(new_id)
  call 200 "Read by ID" GET "/api/enrolments/$id" "$ADMIN"
  call 200 "Update to exactly $LIMIT seats, the limit" PUT "/api/enrolments/$id" "$ADMIN" "$(body TEAM-A 4164-R1 "$LIMIT")"
  call 422 "Update to one seat over the limit" PUT "/api/enrolments/$id" "$ADMIN" "$(body TEAM-A 4164-R1 $((LIMIT + 1)))"
  call 422 "Create with one seat over the limit" POST /api/enrolments "$ADMIN" "$(body TEAM-B 4164-R1 $((LIMIT + 1)))"
  call 409 "Same team, same course again" POST /api/enrolments "$ADMIN" "$(body TEAM-A 4164-R1 1)"
  call 400 "0 seats is not valid" POST /api/enrolments "$ADMIN" "$(body TEAM-B 4164-R1 0)"
  call 404 "Unknown course" POST /api/enrolments "$ADMIN" "$(body TEAM-B 4164-R9 1)"
  call 200 "After all the refused requests it still has $LIMIT seats" GET "/api/enrolments/$id" "$ADMIN"
  call 204 "Cancel" DELETE "/api/enrolments/$id" "$ADMIN"
  call 409 "Cancel again: seats are not released twice" DELETE "/api/enrolments/$id" "$ADMIN"
  call 404 "Unknown enrolment" GET /api/enrolments/ENR-none "$ADMIN"
}

security() {
  echo; echo "===== Security: JWT and roles ====="
  reset
  call 201 "Valid user token can create" POST /api/enrolments "$USER_TOKEN" "$(body TEAM-A 4164-R1 3)"
  local p; p="/api/enrolments/$(new_id)"
  call 200 "Valid user token can read" GET "$p" "$USER_TOKEN"
  call 403 "User token cannot PUT" PUT "$p" "$USER_TOKEN" "$(body TEAM-A 4164-R1 1)"
  call 403 "User token cannot DELETE" DELETE "$p" "$USER_TOKEN"
  call 401 "Missing token" GET "$p" ""
  call 401 "Wrong signature" GET "$p" "$(JWT_KEY=some-other-key-that-is-not-the-real-one scripts/token.sh admin)"
  call 401 "Expired token" GET "$p" "$(scripts/token.sh admin -1)"
  call 401 "Wrong issuer" GET "$p" "$(ISSUER=somebody-else scripts/token.sh admin)"
  call 401 "Wrong audience" GET "$p" "$(AUDIENCE=another-api scripts/token.sh admin)"
  call 200 "Admin token can PUT" PUT "$p" "$ADMIN" "$(body TEAM-A 4164-R1 1)"
  call 204 "Admin token can DELETE" DELETE "$p" "$ADMIN"
}

soap_call() { # EXPECTED_STATUS TITLE XML_FILE EXPECTED_TEXT
  local status
  status=$(curl -s -o "$tmp/body" -w '%{http_code}' "$SOAP_URL/soap/availability" -H 'Content-Type: text/xml; charset=utf-8' \
    -H 'SOAPAction: "http://scm-4164/seats/SeatAvailability/GetAvailability"' --data-binary "@$3") || true
  echo; echo "# $2"; echo "POST /soap/availability  (file $3)"; echo "HTTP $status"; cat "$tmp/body"; echo
  check "$1" "$status"
  grep -q "$4" "$tmp/body" || { echo "UNEXPECTED: $4 is not in the answer"; exit 1; }
}

soap() {
  echo; echo "===== SOAP 1.1: response after a REST transaction, and a Fault ====="
  reset
  soap_call 200 "Before: 4184 seats" clients/soap/get-availability.xml "<Remaining>4184</Remaining>"
  call 201 "REST takes 3 seats" POST /api/enrolments "$ADMIN" "$(body TEAM-A 4164-R1 3)"
  soap_call 200 "After: 4181 seats" clients/soap/get-availability.xml "<Remaining>4181</Remaining>"
  soap_call 500 "Invalid resource ID: SOAP Fault" clients/soap/invalid-resource.xml "<faultcode>s:Client</faultcode>"
}

websocket() {
  echo; echo "===== WebSocket: one open connection ====="
  reset
  local project=clients/SeatWatcher
  local watch="dotnet $project/bin/Debug/net10.0/SeatWatcher.dll" ws_url="ws${REST_URL#http}/ws/seats" i id
  dotnet build "$project" -v quiet -nologo > "$tmp/build" 2>&1 || { cat "$tmp/build"; exit 1; }

  echo; echo "# Handshake without a token"
  TOKEN="" WS_URL="$ws_url" $watch 4164-R1 | tee "$tmp/refused" || true
  grep -q 401 "$tmp/refused" || { echo "UNEXPECTED: the handshake was not refused with 401"; exit 1; }

  # The client stays connected in the background while REST requests are sent.
  TOKEN="$USER_TOKEN" WS_URL="$ws_url" $watch 4164-R9 4164-R1 > "$tmp/ws" 2>&1 &
  watcher=$!
  wait_for '"type":"ack"'
  call 201 "REST create" POST /api/enrolments "$ADMIN" "$(body TEAM-A 4164-R1 3)"
  id=$(new_id)
  call 200 "REST update" PUT "/api/enrolments/$id" "$ADMIN" "$(body TEAM-A 4164-R1 2)"
  call 204 "REST cancel" DELETE "/api/enrolments/$id" "$ADMIN"
  wait_for ENROLMENT_CANCELLED
  kill "$watcher"; watcher=""
  echo; echo "# What the console client printed (4164-R9 does not exist: validation error)"
  cat "$tmp/ws"
  for i in RESOURCE_NOT_FOUND ENROLMENT_CREATED ENROLMENT_UPDATED; do
    grep -q "$i" "$tmp/ws" || { echo "UNEXPECTED: $i is missing"; exit 1; }
  done
}
wait_for() { # waits up to 10 seconds for a text in the console client's output
  local i
  for i in $(seq 1 50); do ! grep -q "$1" "$tmp/ws" || return 0; sleep 0.2; done
  cat "$tmp/ws"; echo "UNEXPECTED: no $1 after 10 seconds"; exit 1
}

[ $# -gt 0 ] || set -- rest security soap websocket
for part in "$@"; do
  case "$part" in
    rest|security|soap|websocket) "$part" ;;
    *) echo "Unknown part: $part"; exit 1 ;;
  esac
done
echo; echo "ALL ANSWERS AS EXPECTED ($*)"
