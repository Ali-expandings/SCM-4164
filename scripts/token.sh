#!/usr/bin/env bash
# Prints a signed JWT (HS256) for a dummy account.
#   scripts/token.sh admin        admin token, valid 60 minutes
#   scripts/token.sh user 5       normal user, valid 5 minutes
#   scripts/token.sh admin -1     already expired
# To make bad tokens for testing: ISSUER=x, AUDIENCE=x or JWT_KEY=<another key> before the command.
set -euo pipefail
cd "$(dirname "$0")/.."
role="${1:?usage: scripts/token.sh admin|user [minutes]}"
minutes="${2:-60}"
if [ -z "${JWT_KEY:-}" ]; then
  [ -f .env ] || { echo "No JWT_KEY and no .env. Run scripts/new-secret.sh first." >&2; exit 1; }
  . ./.env
fi

base64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }

header=$(printf '{"alg":"HS256","typ":"JWT"}' | base64url)
payload=$(printf '{"sub":"demo-%s","role":"%s","iss":"%s","aud":"%s","exp":%d}' \
  "$role" "$role" "${ISSUER:-scm-4164-issuer}" "${AUDIENCE:-scm-4164-api}" "$(( $(date +%s) + minutes * 60 ))" | base64url)
signature=$(printf '%s.%s' "$header" "$payload" | openssl dgst -sha256 -hmac "$JWT_KEY" -binary | base64url)
echo "$header.$payload.$signature"
