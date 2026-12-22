#!/usr/bin/env bash
# Opens the cluster services on localhost only (REST 8080, SOAP 8081, gRPC 5001). Ctrl+C closes them.
set -euo pipefail
k="kubectl --context kind-scm-4164 -n scm-4164 port-forward"
trap 'kill $(jobs -p) 2>/dev/null || true' EXIT
trap 'exit 143' TERM # when another script stops this one, the tunnels must close too
$k svc/enrolment-service "${REST_PORT:-8080}:8080" &
$k svc/enrolment-soap-internal "${SOAP_PORT:-8081}:8081" &
$k svc/seats-service "${GRPC_PORT:-5001}:5001" &
wait
