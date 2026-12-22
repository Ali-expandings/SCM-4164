#!/usr/bin/env bash
# Runs both services on this computer without containers. Ctrl+C stops both.
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/new-secret.sh
set -a; . ./.env; set +a
dotnet build SCM-4164.sln -v quiet -nologo
trap 'kill $(jobs -p) 2>/dev/null || true' EXIT
dotnet src/SeatsService/bin/Debug/net10.0/SeatsService.dll &
dotnet src/EnrolmentService/bin/Debug/net10.0/EnrolmentService.dll &
echo "REST http://localhost:8080/swagger   SOAP http://localhost:8081/soap/availability?wsdl   gRPC localhost:5001"
wait
