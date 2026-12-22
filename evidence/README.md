# Evidence

Every log starts with a label (or pipeline header): what it is, which version, when, and on which computer. Nothing here is edited by hand.

## Captured on the Linux build server

Real runs, without Docker or Kubernetes, because that server has neither.

| File | Shows | Task |
| --- | --- | --- |
| `linux/01-tests.log` | All automated tests, one line per test | 1 to 5, 7a |
| `linux/02-api-demo.log` | REST, security, SOAP and WebSocket against the two running services | 1, 3, 4, 5 |
| `linux/03-pipeline-stops-on-failure.log` | A broken business rule stops the pipeline at the test stage | 6c |

## Captured on the Mac, without Docker or Kubernetes

Real runs on macOS. This Mac has the .NET 11 runtime, so the net10.0 build ran on it with `DOTNET_ROLL_FORWARD=Major`.

| File | Shows | Task |
| --- | --- | --- |
| `mac-local/01-tests.log` | All 65 automated tests | 1 to 5, 7a |
| `mac-local/02-api-demo.log` | REST, security, SOAP and WebSocket against the two running services | 1, 3, 4, 5 |
| `mac-local/03-pipeline-stops-on-failure.log` | A broken business rule stops the pipeline at the test stage | 6c |

## Captured on the Mac, with Docker and Kubernetes

Made by `scripts/mac-demo.sh` with .NET 10, Docker (Colima), kind and kubectl. All ten come from the same version, which is at the top of each log.

- [x] `mac/01-tests.log`: all tests (7a)
- [x] `mac/02-pipeline.log`: test, build, load, deploy, smoke, from a commit (6a, 6b, 6c)
- [x] `mac/03-docker-containers.log`: both containers running and talking over gRPC (6a)
- [x] `mac/04-rest.log`: REST against the cluster (1)
- [x] `mac/05-security.log`: 401 and 403 cases (5)
- [x] `mac/06-soap.log`: response after a REST change, and the Fault (3)
- [x] `mac/07-websocket.log`: ack, error and events on one connection (4)
- [x] `mac/08-grpc-failure.log`: Seats service stopped, POST gives 503 (2b)
- [x] `mac/09-kubernetes.log`: objects, Secret, pod replacement, rolling update (6b)
- [x] `mac/10-pipeline-stops-on-failure.log`: the pipeline stops (6c)

Optional screenshots (`mac/screenshots/`): the Swagger page, the console WebSocket client receiving events, a Jenkins run if used.
