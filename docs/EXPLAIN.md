# How to explain this project

Read this once with the code open. Each part says what is checked, where the code is, what to run, and what to say.

## The whole project in one minute

A **team** enrols on a **course** and takes some **seats**. An enrolment is the *transaction*. A course is the *resource*.

- **Service A, Enrolment** (`src/EnrolmentService`) keeps the enrolments. People talk to it with REST, SOAP or WebSocket.
- **Service B, Seats** (`src/SeatsService`) keeps the seats. Only service A talks to it, with gRPC.

What happens on `POST /api/enrolments`:

1. The JWT is checked. Bad token: 401.
2. The JSON is checked. Bad field: 400.
3. `EnrolmentManager.Create` checks the business rule. Over 5 seats: 422. Same team twice: 409.
4. It asks service B to reserve the seats. Not enough: 409. No answer: 503.
5. **Only now** it saves the enrolment and sends the WebSocket event.

The order is the important idea: *check, then reserve, then save, then notify*. If a step fails, the later steps never
happen, so nothing is half done.

**The files that matter most:** `EnrolmentManager.cs` (all rules) and `SeatStore.cs` (all seat numbers).

## Before the demo

```bash
scripts/new-secret.sh        # once
dotnet test                  # everything green
scripts/run-local.sh         # terminal 1
scripts/demo-api.sh          # terminal 2
```

For the cluster: open Docker Desktop, then `scripts/pipeline.sh`, then `scripts/port-forward.sh`.
Stop `run-local.sh` first, because both use port 8080.

---

## Task 1. REST (3 marks)

**He checks:** two services, my numbers (4184, 4189, 4194), the four operations, status codes, the rule on create **and**
update, Swagger with examples.

| What | File |
| --- | --- |
| URLs and status codes | `src/EnrolmentService/EnrolmentsController.cs` |
| Fields, validation, Swagger examples | `src/EnrolmentService/Models.cs` |
| Business rule | `CheckRules` in `src/EnrolmentService/EnrolmentManager.cs` |
| My numbers | `assignment-config.json` |

```bash
scripts/demo-api.sh rest
dotnet test --filter "Task=1-REST|Task=1-BusinessRule"
```

Swagger: <http://localhost:8080/swagger>. Click *Authorize*, paste the output of `scripts/token.sh admin`.

**Questions he may ask**

- *Where is the rule on update?* `Create` and `Update` both call `CheckRules`. Update passes its own ID, so an enrolment is
  not a duplicate of itself.
- *Why 422 and not 400?* 400 means the request is badly written. 422 means it is written well but breaks a rule.
- *Two requests at the same moment?* `_lock` lets one change run at a time. The test with ten requests at once proves it.
- *Why is a cancelled enrolment still readable?* DELETE sets the status to `Cancelled`. This is how a second DELETE is
  recognised and refused.

## Task 2. gRPC (2 marks)

**He checks:** a proto3 file, a generated client, reserve / adjust / release, bad requests refused, no double release, no
success when gRPC is down, nothing changed after a failure.

| What | File |
| --- | --- |
| Contract | `protos/seats.proto` |
| Server | `src/SeatsService/SeatsGrpcService.cs` (translates), `SeatStore.cs` (does the work) |
| Client calls | `CallSeats` in `EnrolmentManager.cs` |

```bash
dotnet test --filter "Task=2-gRPC|Task=2-InsufficientCapacity|Task=2-gRPCFailure"
```

**Questions he may ask**

- *Where is the generated client?* It is made from the `.proto` during the build, in `obj/`. The `<Protobuf ...>` line in each
  `.csproj` asks for it: `Client` in A, `Server` in B.
- *How do you stop a double release?* Two walls. A refuses to cancel twice (409). B remembers `Released = true` and answers
  `FailedPrecondition`.
- *gRPC is down?* `CallSeats` waits 3 seconds at most, then throws, and the API answers 503. The save line is after the call, so
  it is never reached.
- *B comes back after a failure?* A reconnects in about a second. `ConnectTimeout` in `Program.cs` stops an old connection attempt
  from hanging. Without it, A kept answering 503 long after B was back (found while testing on Kubernetes).
- *What if B did the work but the answer was lost?* A sends the opposite call (`undo`) to put the seats back.
- *Is remaining stored?* No. It is capacity minus the active reservations, calculated each time, so it cannot become wrong.

## Task 3. SOAP (2 marks)

**He checks:** SOAP 1.1, a WSDL, a read-only operation that gets its answer from B, a response that shows a REST change, a Fault
for a bad ID.

| What | File |
| --- | --- |
| Contract and code | `src/EnrolmentService/SeatAvailabilitySoap.cs` |
| Endpoint | `UseServiceModel` in `src/EnrolmentService/Program.cs` |
| Requests | `clients/soap/get-availability.xml`, `invalid-resource.xml` |
| WSDL | `docs/seat-availability.wsdl` |

```bash
scripts/demo-api.sh soap         # 4184, then a REST POST of 3 seats, then 4181, then the Fault
dotnet test --filter "Task=3-SOAP"
```

**Questions he may ask**

- *Why is it 1.1?* `BasicHttpBinding` is SOAP 1.1. You can see it in the namespace `schemas.xmlsoap.org/soap/envelope`.
- *Why HTTP 500 for a Fault?* SOAP 1.1 says so. `faultcode` `Client` means the caller made the mistake.

## Task 4. WebSocket (2 marks)

**He checks:** a connection that stays open, a JSON subscribe with an ack or an error, and an event after create, update and
cancel with transaction ID, resource ID, event type and remaining seats.

| What | File |
| --- | --- |
| Endpoint and events | `src/EnrolmentService/SeatEvents.cs` |
| Where events are sent from | `events.Publish(...)` in `EnrolmentManager.cs` |
| Console client | `clients/SeatWatcher/Program.cs` |

```bash
# terminal 2: leave it open
TOKEN=$(scripts/token.sh user) dotnet run --project clients/SeatWatcher -- 4164-R1
# terminal 3: send POST, PUT, DELETE and watch terminal 2
```

`scripts/demo-api.sh websocket` does both by itself.

**Questions he may ask**

- *Who gets an event?* Only connections that subscribed to that course.
- *Is a failed request notified?* No. `Publish` is after the save.
- *Moving to another course?* Both courses changed, so there are two events.

## Task 5. Security (2 marks)

**He checks:** signature, expiry, issuer, audience; valid, invalid and missing tokens; 403 for a normal user on PUT and DELETE;
no secret in Git; SOAP and gRPC internal.

| What | File |
| --- | --- |
| Token checks | `AddSecurity` in `Program.cs` |
| Admin only | `[Authorize(Roles = "admin")]` in `EnrolmentsController.cs` |
| WebSocket protection | `.RequireAuthorization()` in `Program.cs` |
| Make a token | `scripts/token.sh` |

```bash
scripts/demo-api.sh security
dotnet test --filter "Task=5-Security"
git log --all --oneline -- .env      # prints nothing: it was never committed
```

**Questions he may ask**

- *401 or 403?* 401: I don't know who you are. 403: I know you, but you may not do this.
- *Where is the key?* In `.env` here and in the Secret `enrolment-secret` in Kubernetes. The service refuses to start without it.
- *How is SOAP internal?* It has its own port, 8081, and its own ClusterIP Service. The same path on 8080 gives 404.

## Task 6. Docker, Kubernetes, pipeline (3 marks)

**He checks:** two Dockerfiles, version tags, containers that talk; the namespace, Deployments, Services, a Secret, a rolling
update; a pipeline from a commit that stops on failure and leaves a log.

| What | File |
| --- | --- |
| Images | `src/*/Dockerfile` (first part builds, second part only runs) |
| Cluster | `k8s/*.yaml` |
| Pipeline | `scripts/pipeline.sh`, `Jenkinsfile` |

```bash
scripts/pipeline.sh                  # test, build, load, deploy, smoke
scripts/pipeline.sh --prove-stop     # breaks the rule on purpose: must stop at "test"
kubectl -n scm-4164 get all
kubectl -n scm-4164 delete pod -l app=enrolment-service      # Kubernetes makes a new one
kubectl -n scm-4164 rollout restart deployment/enrolment-service
kubectl -n scm-4164 rollout status deployment/enrolment-service
```

**Questions he may ask**

- *How does A find B?* The variable `SEATS_SERVICE_URL=http://seats-service:5001`. Kubernetes DNS knows the Service name.
- *How does it stop on failure?* `set -euo pipefail`: the first command that fails ends the script.
- *Why from a commit?* `git archive` makes a clean copy of the commit, so unsaved changes can never be deployed.
- *Why one replica?* The data is in memory. Two copies would have different numbers.
- *What does the rolling update do?* It starts the new pod, waits until it is ready, then stops the old one.

## Task 7. Tests (0.5) and the live change (0.5)

**He checks:** a test for every case above, and that you can change something and prove it.

`dotnet test` runs 65 tests. Each one starts both real services with fresh data. To check that nothing changed after a
failure, the tests ask service B directly (`Remaining(...)` in `TestBase.cs`).

---

# Five live changes to practise

All five were tried with exactly these edits, and all tests passed. Steps for each: edit, run the test, say what you changed.
To go back: `git checkout .`

Tip: change the **test first** and run it. It fails. Then change the code. It passes. That shows you understand it.

## 1. "Change the limit from 5 seats to 4"

`assignment-config.json`:

```json
"maxSeatsPerEnrolment": 4
```

`tests/ScmTests/RestTests.cs`, in `Config_has_my_assignment_values`:

```csharp
Assert.Equal(4, Config.MaxSeatsPerEnrolment);
```

```bash
dotnet test --filter "Task=1-BusinessRule|Task=1-REST"
```

Say: *the limit is configuration, so the code does not change. The boundary tests read it and now try 4 and 5.*

## 2. "Add a fourth course with 4199 seats"

`assignment-config.json` (mind the comma after R3):

```json
{ "id": "4164-R3", "capacity": 4194 },
{ "id": "4164-R4", "capacity": 4199 }
```

`tests/ScmTests/GrpcTests.cs`, under the other `InlineData` lines:

```csharp
[InlineData("4164-R4", 4199)]
```

`tests/ScmTests/RestTests.cs`, in `Config_has_my_assignment_values`, add to the list: `, ("4164-R4", 4199)`

```bash
dotnet test --filter "Task=2-gRPC|Task=1-REST"
```

## 3. "Let a manager update, but not delete"

`src/EnrolmentService/EnrolmentsController.cs`, above `Update` (the one under `[HttpPut("{id}")]`):

```csharp
[Authorize(Roles = "admin,manager")]
```

`tests/ScmTests/SecurityTests.cs`, a new test:

```csharp
[Fact]
public async Task Manager_can_put_but_not_delete()
{
    var id = (await Created("TEAM-A", R1, 3)).Id;
    var manager = Token("manager");
    Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/enrolments/{id}", Body("TEAM-A", R1, 1), manager)).StatusCode);
    Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Delete, $"/api/enrolments/{id}", null, manager)).StatusCode);
}
```

```bash
dotnet test --filter "Task=5-Security"
```

By hand: `scripts/token.sh manager`.

## 4. "Add an endpoint that lists all enrolments"

`src/EnrolmentService/EnrolmentManager.cs`, above `Create`:

```csharp
public IEnumerable<Enrolment> GetAll() => _enrolments.Values;
```

`src/EnrolmentService/EnrolmentsController.cs`, above the comment of `Get`:

```csharp
/// <summary>List all enrolments.</summary>
[HttpGet]
public IEnumerable<Enrolment> GetAll() => manager.GetAll();
```

`tests/ScmTests/RestTests.cs`, a new test:

```csharp
[Fact]
public async Task List_returns_all_enrolments()
{
    await Created("TEAM-A", R1, 3);
    await Created("TEAM-B", R1, 1);
    var response = await Send(HttpMethod.Get, "/api/enrolments");
    Assert.Equal(2, (await response.Content.ReadFromJsonAsync<Enrolment[]>())!.Length);
}
```

```bash
dotnet test --filter "Task=1-REST"
```

It is protected already: `[Authorize]` is on the whole controller.

## 5. "Let the WebSocket client unsubscribe"

`src/EnrolmentService/SeatEvents.cs`, in `Answer`, above `if (message?.Action != "subscribe")`:

```csharp
if (message?.Action == "unsubscribe")
{
    connection.Courses.TryRemove(message.ResourceId ?? "", out _);
    return new { type = "ack", action = "unsubscribe", resourceId = message.ResourceId };
}
```

`tests/ScmTests/WebSocketTests.cs`, a new test:

```csharp
[Fact]
public async Task Unsubscribe_stops_the_events()
{
    using var socket = await Connect(Token("user"));
    await Subscribe(socket, R1);
    await Subscribe(socket, R2);
    var ack = await Ask(socket, """{"action":"unsubscribe","resourceId":"4164-R1"}""");
    Assert.Equal("unsubscribe", ack.GetProperty("action").GetString());

    await Created("TEAM-A", R1, 1);           // no event any more
    var id = (await Created("TEAM-A", R2, 1)).Id;
    AssertEvent(await Receive(socket), "ENROLMENT_CREATED", id, R2, 4188);
}
```

```bash
dotnet test --filter "Task=4-WebSocket"
```

## If he asks for something else

| He says | Go to |
| --- | --- |
| "Change a status code or an error message" | `CheckRules` in `EnrolmentManager.cs` |
| "Change a validation" | the attribute above the field in `Models.cs` |
| "Change an event name" | `events.Publish("...")` in `EnrolmentManager.cs` |
| "Add a field to the event" | `Publish` in `SeatEvents.cs` |
| "Make tokens shorter" | the minutes in `scripts/token.sh` |
| "Deploy the change" | commit it, then `scripts/pipeline.sh` |

After changing a REST or SOAP contract, run `scripts/export-contracts.sh` while the services run, and commit `docs/`.
