#!/usr/bin/env bash
# Test -> build images -> load into kind -> deploy -> smoke test. Stops at the first error.
#   scripts/pipeline.sh                 all stages
#   scripts/pipeline.sh test build      only these stages (the Jenkinsfile runs them one by one)
#   scripts/pipeline.sh --prove-stop    breaks the business rule in the temporary copy: must stop at "test"
# It always works on a clean copy of a Git commit (COMMIT, default HEAD), never on unsaved files.
# The log is written to PIPELINE_LOG (default evidence/pipeline-<version>.log).
set -euo pipefail
cd "$(dirname "$0")/.."

COMMIT=$(git rev-parse "${COMMIT:-HEAD}")
VERSION="1.0.$(git rev-list --count "$COMMIT")-$(git rev-parse --short=7 "$COMMIT")"
CLUSTER=scm-4164
KUBECTL="kubectl --context kind-$CLUSTER -n scm-4164"
ROOT=$(pwd)
PROVE_STOP=no
if [ "${1:-}" = "--prove-stop" ]; then PROVE_STOP=yes; shift; fi
[ $# -gt 0 ] || set -- test build load deploy smoke
STAGES="$*"
LOG="${PIPELINE_LOG:-evidence/pipeline-$VERSION.log}"
export BUILDX_NO_DEFAULT_ATTESTATIONS=1 # plain images, so that "kind load" accepts them

stage_test() {
  if [ "$PROVE_STOP" = yes ]; then
    echo "PROVE STOP: changing the seat limit to 99 in the temporary copy"
    sed 's/"maxSeatsPerEnrolment": [0-9]*/"maxSeatsPerEnrolment": 99/' assignment-config.json > changed.json
    mv changed.json assignment-config.json
  fi
  dotnet test tests/ScmTests --nologo
}

stage_build() {
  docker build -f src/SeatsService/Dockerfile -t "seats-service-4164:$VERSION" .
  docker build -f src/EnrolmentService/Dockerfile -t "enrolment-service-4164:$VERSION" .
}

stage_load() {
  kind get clusters | grep -qx "$CLUSTER" || kind create cluster --name "$CLUSTER" --wait 120s
  kind load docker-image "seats-service-4164:$VERSION" "enrolment-service-4164:$VERSION" --name "$CLUSTER"
}

stage_deploy() {
  if [ -z "${JWT_KEY:-}" ]; then
    "$ROOT/scripts/new-secret.sh"
    . "$ROOT/.env"
  fi
  $KUBECTL apply -f k8s/namespace.yaml
  # The key goes through a pipe: it is never printed and never written to a manifest.
  printf '%s' "$JWT_KEY" \
    | $KUBECTL create secret generic enrolment-secret --from-file=JWT_KEY=/dev/stdin --dry-run=client -o yaml \
    | $KUBECTL apply -f -
  sed "s/IMAGE_TAG/$VERSION/" k8s/seats.yaml | $KUBECTL apply -f -
  $KUBECTL rollout status deployment/seats-service --timeout=120s
  sed "s/IMAGE_TAG/$VERSION/" k8s/enrolment.yaml | $KUBECTL apply -f -
  $KUBECTL rollout status deployment/enrolment-service --timeout=120s
  $KUBECTL get deployments,services,pods -o wide
}

stage_smoke() {
  REST_PORT=18080 SOAP_PORT=18081 GRPC_PORT=15001 "$ROOT/scripts/port-forward.sh" > /dev/null 2>&1 &
  FORWARD=$!
  for _ in $(seq 1 50); do curl -s http://localhost:18080/health > /dev/null && break; sleep 0.2; done
  if [ -z "${JWT_KEY:-}" ]; then . "$ROOT/.env"; fi
  export JWT_KEY
  REST_URL=http://localhost:18080 SOAP_URL=http://localhost:18081 scripts/demo-api.sh rest soap
}

FORWARD=""
STAGE=start
finish() {
  local code=$?
  [ -z "$FORWARD" ] || kill "$FORWARD" 2>/dev/null || true
  rm -rf "$WORK"
  echo
  if [ $code -eq 0 ]; then echo "PIPELINE PASSED: $VERSION (stages: $STAGES)"; else echo "PIPELINE STOPPED at stage '$STAGE' (exit $code). Later stages did not run."; fi
}

main() {
  trap finish EXIT
  WORK=$(cd "$(mktemp -d)" && pwd -P) # real path: on macOS the temp folder is a link and the build fails
  echo "Pipeline $VERSION | commit $COMMIT | $(date -u +%Y-%m-%dT%H:%M:%SZ) | $(uname -sm)"
  echo "Tools: dotnet $(dotnet --version) | $(docker --version 2>/dev/null || echo 'no docker') | $(kind --version 2>/dev/null || echo 'no kind') | kubectl $(kubectl version --client 2>/dev/null | head -1 || true)"
  [ -z "$(git status --porcelain)" ] || echo "Note: files that are not committed are NOT part of this run."
  git archive "$COMMIT" | tar -x -C "$WORK"
  cd "$WORK"
  for STAGE in "$@"; do
    echo; echo "=== STAGE: $STAGE ==="
    "stage_$STAGE"
  done
  exit 0 # the bash 3.2 of macOS runs "finish" here only after an explicit exit
}

mkdir -p "$(dirname "$LOG")"
main "$@" 2>&1 | tee "$LOG"
