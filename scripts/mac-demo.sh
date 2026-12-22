#!/usr/bin/env bash
# Runs the whole project on this computer and saves one labelled log per topic in evidence/mac/.
#   scripts/mac-demo.sh              everything
#   scripts/mac-demo.sh 5 6          only steps 5 and 6 (needs the cluster from step 2)
#   scripts/mac-demo.sh --clean      delete the kind cluster (the logs stay)
# Commit your changes first: the pipeline deploys the last commit. Docker Desktop must be running.
set -euo pipefail
cd "$(dirname "$0")/.."
OUT=evidence/mac
CLUSTER=scm-4164
KUBECTL="kubectl --context kind-$CLUSTER -n scm-4164"
FORWARD=""

if [ "${1:-}" = "--clean" ]; then kind delete cluster --name $CLUSTER; exit; fi

for tool in git dotnet docker kind kubectl curl openssl; do
  command -v $tool > /dev/null || { echo "Missing: $tool (see README, Setup)"; exit 1; }
done
docker info > /dev/null 2>&1 || { echo "Docker is not running. Open Docker Desktop first."; exit 1; }
scripts/new-secret.sh
mkdir -p $OUT
VERSION="1.0.$(git rev-list --count HEAD)-$(git rev-parse --short=7 HEAD)"

forward() { # the tunnel must be opened again whenever a pod was replaced
  unforward
  scripts/port-forward.sh > /dev/null 2>&1 & FORWARD=$!
  local i
  for i in $(seq 1 100); do
    if curl -s http://localhost:8080/health > /dev/null && curl -s "http://localhost:8081/soap/availability?wsdl" > /dev/null; then return 0; fi
    sleep 0.2
  done
  echo "Port-forward did not open"; return 1
}
unforward() { [ -z "$FORWARD" ] || { kill "$FORWARD" 2>/dev/null || true; wait "$FORWARD" 2>/dev/null || true; FORWARD=""; }; }
trap unforward EXIT

show() { echo; echo "\$ $*"; "$@"; }

step_1() { dotnet test tests/ScmTests --nologo --logger "console;verbosity=normal"; }
step_2() { PIPELINE_LOG=$(mktemp) scripts/pipeline.sh; }
step_3() { show docker image ls --filter "reference=*-service-4164"; scripts/containers.sh "$VERSION"; }
step_4() { forward; scripts/demo-api.sh rest; }
step_5() { forward; scripts/demo-api.sh security; }
step_6() { forward; scripts/demo-api.sh soap; }
step_7() { forward; scripts/demo-api.sh websocket; }

step_8() {
  local json='{"teamId":"TEAM-G","resourceId":"4164-R2","seats":2}' status
  forward
  echo "# Stop the Seats service (0 pods)"
  show $KUBECTL scale deployment/seats-service --replicas=0
  $KUBECTL wait --for=delete pod -l app=seats-service --timeout=60s
  echo; echo "# POST must be 503, not a success"
  status=$(curl -s -o /dev/stdout -w ' HTTP %{http_code}' -X POST http://localhost:8080/api/enrolments \
    -H "Authorization: Bearer $(scripts/token.sh admin)" -H 'Content-Type: application/json' -d "$json")
  echo "POST /api/enrolments $json"; echo "$status"
  case "$status" in *"HTTP 503") ;; *) echo "UNEXPECTED: wanted 503"; return 1 ;; esac
  echo; echo "# Start it again. The same POST works, so the failed one saved nothing (it would be a duplicate)."
  show $KUBECTL scale deployment/seats-service --replicas=1
  $KUBECTL rollout status deployment/seats-service --timeout=120s
  sleep 2
  status=$(curl -s -o /dev/stdout -w ' HTTP %{http_code}' -X POST http://localhost:8080/api/enrolments \
    -H "Authorization: Bearer $(scripts/token.sh admin)" -H 'Content-Type: application/json' -d "$json")
  echo "$status"
  case "$status" in *"HTTP 201") ;; *) echo "UNEXPECTED: wanted 201"; return 1 ;; esac
}

step_9() {
  show $KUBECTL get all -o wide
  echo; echo "# The Secret exists; only its size is shown"
  show $KUBECTL describe secret enrolment-secret
  echo; echo "# Pod replacement: delete the pod, Kubernetes creates a new one"
  show $KUBECTL delete pod -l app=enrolment-service
  $KUBECTL rollout status deployment/enrolment-service --timeout=120s
  show $KUBECTL get pods
  echo; echo "# Rolling update to a new tag (the same build with a second tag)"
  docker tag "enrolment-service-4164:$VERSION" "enrolment-service-4164:$VERSION-next"
  kind load docker-image "enrolment-service-4164:$VERSION-next" --name $CLUSTER
  show $KUBECTL set image deployment/enrolment-service "enrolment-service=enrolment-service-4164:$VERSION-next"
  show $KUBECTL rollout status deployment/enrolment-service --timeout=120s
  show $KUBECTL rollout history deployment/enrolment-service
  show $KUBECTL get pods -o wide
  show $KUBECTL get events --field-selector reason=ScalingReplicaSet
  echo; echo "# The API still works after the update"
  forward
  scripts/demo-api.sh soap
}

step_10() {
  if PIPELINE_LOG=$(mktemp) scripts/pipeline.sh --prove-stop; then
    echo "UNEXPECTED: the pipeline did not stop"; return 1
  fi
  echo "OK: the broken version was not built and not deployed."
}

name_of() {
  case $1 in
    1) echo 01-tests ;;      2) echo 02-pipeline ;;      3) echo 03-docker-containers ;;
    4) echo 04-rest ;;       5) echo 05-security ;;      6) echo 06-soap ;;
    7) echo 07-websocket ;;  8) echo 08-grpc-failure ;;  9) echo 09-kubernetes ;;
    10) echo 10-pipeline-stops-on-failure ;;
    *) echo "Unknown step: $1" >&2; exit 1 ;;
  esac
}

# Internal: runs one step in its own process, so that any error stops it.
if [ "${1:-}" = "--run" ]; then
  echo "LABEL: $(name_of "$2") | SCM-4164 | version $VERSION | $(date '+%Y-%m-%d %H:%M:%S') | $(uname -srm)"
  "step_$2"
  echo; echo "STEP PASSED: $(name_of "$2")"
  exit
fi

[ $# -gt 0 ] || set -- 1 2 3 4 5 6 7 8 9 10
for n in "$@"; do
  name=$(name_of "$n")
  echo; echo "################ $name ################"
  # A file called *.log always belongs to a step that passed. A failed step leaves *.failed.txt.
  if scripts/mac-demo.sh --run "$n" 2>&1 | tee "$OUT/$name.running"; then
    rm -f "$OUT/$name.failed.txt"
    mv "$OUT/$name.running" "$OUT/$name.log"
  else
    mv "$OUT/$name.running" "$OUT/$name.failed.txt"
    echo "STEP FAILED: $name. Read $OUT/$name.failed.txt, fix it, then run: scripts/mac-demo.sh $n"
    exit 1
  fi
done
echo; echo "Finished. Logs: $OUT/*.log. Read them, then commit and push the evidence folder."
