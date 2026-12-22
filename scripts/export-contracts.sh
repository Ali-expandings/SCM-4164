#!/usr/bin/env bash
# Saves the OpenAPI and WSDL files of the running service into docs/. Run it after changing an API.
set -euo pipefail
cd "$(dirname "$0")/.."
curl -fsS "${REST_URL:-http://localhost:8080}/swagger/v1/swagger.json" -o docs/openapi.json
curl -fsS "${SOAP_URL:-http://localhost:8081}/soap/availability?singleWsdl" -o docs/seat-availability.wsdl
echo "Saved docs/openapi.json and docs/seat-availability.wsdl"
