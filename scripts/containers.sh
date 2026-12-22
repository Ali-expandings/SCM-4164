#!/usr/bin/env bash
# Runs both images as plain Docker containers (no Kubernetes) and checks that A reaches B over gRPC.
#   scripts/containers.sh [version]     default: the version of the current commit (built by pipeline.sh build)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:-1.0.$(git rev-list --count HEAD)-$(git rev-parse --short=7 HEAD)}"
NET=scm-4164-net
[ -n "${JWT_KEY:-}" ] || { scripts/new-secret.sh; . ./.env; }
export JWT_KEY

cleanup() { docker rm -f seats-service enrolment-service > /dev/null 2>&1 || true; docker network rm $NET > /dev/null 2>&1 || true; }
trap cleanup EXIT
cleanup

docker network create $NET
docker run -d --name seats-service --network $NET "seats-service-4164:$VERSION"
docker run -d --name enrolment-service --network $NET -e JWT_KEY -e SEATS_SERVICE_URL=http://seats-service:5001 \
  -p 127.0.0.1:28080:8080 -p 127.0.0.1:28081:8081 "enrolment-service-4164:$VERSION"
for _ in $(seq 1 100); do curl -s http://localhost:28080/health > /dev/null && break; sleep 0.2; done

docker ps --filter network=$NET --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}\t{{.Ports}}'
# Every number in these answers comes from the other container.
REST_URL=http://localhost:28080 SOAP_URL=http://localhost:28081 scripts/demo-api.sh soap

echo; echo "# Stop the Seats container: a new enrolment must fail with 503"
docker stop seats-service > /dev/null
status=$(curl -s -o /dev/stdout -w ' HTTP %{http_code}' -X POST http://localhost:28080/api/enrolments \
  -H "Authorization: Bearer $(scripts/token.sh admin)" -H 'Content-Type: application/json' \
  -d '{"teamId":"TEAM-Z","resourceId":"4164-R1","seats":1}')
echo "$status"
case "$status" in *"HTTP 503") echo "CONTAINERS OK" ;; *) echo "UNEXPECTED: wanted 503"; exit 1 ;; esac
