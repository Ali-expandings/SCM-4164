# SCM-4164: Training, Enrolment / Seat capacity

Practical assignment for Software Configuration Management (Dr. Youssef Senousy, lectures 4, 5 and 6).

| Item | Value |
| --- | --- |
| Assignment number (N) | 4164 (student ID ends in 4163, plus 1) |
| Project | Training: Enrolment / Seat capacity |
| Business rule | One active enrolment per team per course; no more than **5** seats per enrolment |
| Resources and initial capacity | 4164-R1 = 4184, 4164-R2 = 4189, 4164-R3 = 4194 |
| Kubernetes namespace | `scm-4164` |
| Images | `enrolment-service-4164`, `seats-service-4164` |

These values are in [assignment-config.json](assignment-config.json). Both services read that file when they start.

## How it works

```
REST / WebSocket :8080 ─┐
                        ├─ Enrolment service (A) ── gRPC :5001 ──> Seats service (B)
SOAP 1.1 :8081 ─────────┘   owns the enrolments                    owns the capacity
```

Service A never stores capacity. It asks service B for every read and every change. Data is in memory, with one replica
per service. `POST /api/admin/reset` (admin token) puts both services back to the initial data.

| Folder | Content |
| --- | --- |
| `src/EnrolmentService` | Service A: REST, SOAP, WebSocket, JWT, Dockerfile |
| `src/SeatsService` | Service B: gRPC server, capacity, Dockerfile |
| `protos/seats.proto` | gRPC contract |
| `docs/` | `openapi.json`, `seat-availability.wsdl`, `EXPLAIN.md` |
| `clients/` | Console WebSocket client, SOAP request files |
| `tests/ScmTests` | Automated tests |
| `k8s/` | Kubernetes manifests |
| `scripts/`, `Jenkinsfile` | Tokens, demo, pipeline |
| `evidence/` | Labelled logs |

## Setup

Needed: Git, .NET 10 SDK, Docker Desktop (or Colima), kind, kubectl, and the `curl` and `openssl` commands. On macOS:

```bash
brew install --cask dotnet-sdk@10 docker-desktop
brew install kind kubectl
dotnet --list-sdks    # must list a 10.x version
```

Then, once per computer, create the signing key. It goes into `.env`, which Git ignores:

```bash
scripts/new-secret.sh
```

## Run without containers

```bash
scripts/run-local.sh             # both services; Ctrl+C stops them
scripts/demo-api.sh              # in a second terminal: checks REST, security, SOAP and WebSocket
```

Swagger is at <http://localhost:8080/swagger>, the WSDL at <http://localhost:8081/soap/availability?wsdl>.

## Token generation

```bash
scripts/token.sh admin           # admin, 60 minutes
scripts/token.sh user 5          # normal user, 5 minutes
scripts/token.sh admin -1        # already expired
ISSUER=wrong scripts/token.sh admin      # bad issuer (AUDIENCE and JWT_KEY work the same way)
```

| Role | Can do |
| --- | --- |
| `user` | POST, GET, WebSocket |
| `admin` | the same, plus PUT, DELETE and reset |

## Try it by hand

```bash
ADMIN=$(scripts/token.sh admin)
curl -i -X POST http://localhost:8080/api/enrolments -H "Authorization: Bearer $ADMIN" \
  -H 'Content-Type: application/json' -d '{"teamId":"TEAM-A","resourceId":"4164-R1","seats":3}'

# SOAP
curl -i http://localhost:8081/soap/availability -H 'Content-Type: text/xml' \
  -H 'SOAPAction: "http://scm-4164/seats/SeatAvailability/GetAvailability"' \
  --data-binary @clients/soap/get-availability.xml

# WebSocket console client: leave it open and send REST requests from another terminal
TOKEN=$(scripts/token.sh user) dotnet run --project clients/SeatWatcher -- 4164-R1
```

| Status | Meaning |
| --- | --- |
| 200 / 201 / 204 | Read or updated / created / cancelled |
| 400 | Invalid JSON or field |
| 401 / 403 | No valid token / valid token without the admin role |
| 404 | Unknown enrolment or course |
| 409 | Duplicate enrolment, already cancelled, or not enough seats |
| 422 | More seats than the limit |
| 503 | The Seats service did not answer; nothing was changed |

## Test

```bash
dotnet test                                       # everything
dotnet test --filter "Task=1-BusinessRule"        # one group
```

Groups: `1-REST`, `1-BusinessRule`, `2-gRPC`, `2-InsufficientCapacity`, `2-gRPCFailure`, `3-SOAP`, `4-WebSocket`,
`5-Security`. Every test starts both real services on free ports and talks to them over the network.

## Deploy

```bash
scripts/pipeline.sh              # last commit: test, build images, load into kind, deploy, smoke test
scripts/port-forward.sh          # then open the cluster services on localhost (8080, 8081, 5001)
scripts/pipeline.sh --prove-stop # shows that a broken business rule stops the pipeline
scripts/containers.sh            # the two images as plain Docker containers
scripts/mac-demo.sh              # all of the above, one labelled log per topic in evidence/mac/
scripts/mac-demo.sh --clean      # delete the cluster
```

The pipeline works on a clean copy of the commit and stops at the first error. Images are tagged
`1.0.<number of commits>-<commit>`. The `Jenkinsfile` runs the same script stage by stage and takes the signing key from
a Jenkins "Secret text" credential called `jwt-key-4164`.

## Security notes

- The signing key is created on each computer and given at runtime: `.env` locally, a Kubernetes Secret in the cluster.
- SOAP has its own port and its own ClusterIP Service. gRPC and SOAP are never published; use port-forwarding.
- HTTP, `ws` and h2c have no encryption. That is only for this isolated local setup.

## Known limits

- Data is lost when a pod is replaced. If only one service restarts, use the reset request so both agree again.
- During a rolling update two pods of the same service run for a few seconds.
- The token is checked when the WebSocket opens, not again while it stays open.

## Dependency versions

| Package or image | Version | Used for |
| --- | --- | --- |
| .NET SDK / runtime | 10.0 (LTS) | everything |
| Grpc.AspNetCore, Grpc.AspNetCore.HealthChecks | 2.85.0 | gRPC server, client and health probe |
| CoreWCF.Http, CoreWCF.Primitives | 1.9.2 | SOAP 1.1 and WSDL |
| Microsoft.AspNetCore.Authentication.JwtBearer | 10.0.16 | JWT validation |
| Swashbuckle.AspNetCore | 10.3.1 | OpenAPI and Swagger page |
| Microsoft.Bcl.Cryptography | 10.0.16 | security fix for a package that CoreWCF brings |
| xunit / xunit.runner.visualstudio / Microsoft.NET.Test.Sdk | 2.9.3 / 3.1.5 / 18.13.0 | tests |
| mcr.microsoft.com/dotnet/sdk, aspnet | 10.0 | images |

The versions of Docker, kind and kubectl used for the evidence are at the top of `evidence/mac/02-pipeline.log`.

## Sources of external code

Only the NuGet packages and Docker images in the table above. The C# classes for gRPC are generated from
`protos/seats.proto` at build time. `docs/openapi.json` and `docs/seat-availability.wsdl` are exported from the running
service with `scripts/export-contracts.sh`. Documentation used:
[ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/), [CoreWCF](https://github.com/CoreWCF/CoreWCF),
[kind](https://kind.sigs.k8s.io/docs/user/quick-start/), [Kubernetes](https://kubernetes.io/docs/).
