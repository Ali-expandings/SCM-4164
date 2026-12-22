using System.Collections.Concurrent;
using Grpc.Core;
using Seats.V1;

namespace EnrolmentService;

/// <summary>
/// The business logic. Order of every operation: check the rules, call the Seats service,
/// and only then save and notify. If any step throws, nothing was saved here.
/// </summary>
public class EnrolmentManager(Seats.V1.Seats.SeatsClient seats, SeatEvents events, IConfiguration config)
{
    private readonly int _maxSeats = config.GetValue<int>("maxSeatsPerEnrolment");
    private readonly ConcurrentDictionary<string, Enrolment> _enrolments = new();

    // One change at a time, so two requests cannot both pass the "one active enrolment" check.
    private readonly SemaphoreSlim _lock = new(1, 1);

    public Enrolment Get(string id) =>
        _enrolments.TryGetValue(id, out var enrolment)
            ? enrolment
            : throw new ApiException(404, "ENROLMENT_NOT_FOUND", $"Enrolment '{id}' does not exist.");

    public Task<Enrolment> Create(EnrolmentRequest request) => Locked(async () =>
    {
        CheckRules(request, ownId: null);
        var id = $"ENR-{Guid.NewGuid():N}"[..12];

        var reply = await CallSeats(
            o => seats.ReserveAsync(new ReserveRequest { ReservationId = id, ResourceId = request.ResourceId, Seats = request.Seats }, o),
            undo: o => seats.ReleaseAsync(new ReleaseRequest { ReservationId = id }, o).ResponseAsync);

        var enrolment = Save(id, request, EnrolmentStatus.Active);
        events.Publish("ENROLMENT_CREATED", id, enrolment.ResourceId, reply.Remaining);
        return enrolment;
    });

    public Task<Enrolment> Update(string id, EnrolmentRequest request) => Locked(async () =>
    {
        var current = GetActive(id);
        CheckRules(request, ownId: id);

        var reply = await CallSeats(
            o => seats.AdjustAsync(new AdjustRequest { ReservationId = id, ResourceId = request.ResourceId, Seats = request.Seats }, o),
            undo: o => seats.AdjustAsync(new AdjustRequest { ReservationId = id, ResourceId = current.ResourceId, Seats = current.Seats }, o).ResponseAsync);

        var updated = Save(id, request, EnrolmentStatus.Active);
        events.Publish("ENROLMENT_UPDATED", id, updated.ResourceId, reply.Remaining);
        if (updated.ResourceId != current.ResourceId) // moved: the old course got seats back
            events.Publish("ENROLMENT_UPDATED", id, current.ResourceId, reply.PreviousResourceRemaining);
        return updated;
    });

    public Task<Enrolment> Cancel(string id) => Locked(async () =>
    {
        var current = GetActive(id); // a second DELETE stops here, before any release

        var reply = await CallSeats(
            o => seats.ReleaseAsync(new ReleaseRequest { ReservationId = id }, o));

        var request = new EnrolmentRequest { TeamId = current.TeamId, ResourceId = current.ResourceId, Seats = current.Seats };
        var cancelled = Save(id, request, EnrolmentStatus.Cancelled);
        events.Publish("ENROLMENT_CANCELLED", id, cancelled.ResourceId, reply.Remaining);
        return cancelled;
    });

    public Task<AvailabilityReply> GetAvailability(string resourceId) => CallSeats(
        o => seats.GetAvailabilityAsync(new AvailabilityRequest { ResourceId = resourceId }, o));

    /// <summary>Puts both services back to the initial data.</summary>
    public Task<bool> Reset() => Locked(async () =>
    {
        await CallSeats(o => seats.ResetAsync(new ResetRequest(), o));
        _enrolments.Clear();
        return true;
    });

    // ---- Business rule: used by both Create and Update ----
    private void CheckRules(EnrolmentRequest request, string? ownId)
    {
        if (request.Seats > _maxSeats)
            throw new ApiException(422, "SEAT_LIMIT_EXCEEDED", $"An enrolment can have at most {_maxSeats} seats.");

        var duplicate = _enrolments.Values.Any(e =>
            e.Id != ownId
            && e.Status == EnrolmentStatus.Active
            && e.ResourceId == request.ResourceId
            && e.TeamId.Equals(request.TeamId, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
            throw new ApiException(409, "DUPLICATE_ENROLMENT",
                $"Team '{request.TeamId}' already has an active enrolment on course '{request.ResourceId}'.");
    }

    private Enrolment GetActive(string id)
    {
        var enrolment = Get(id);
        return enrolment.Status == EnrolmentStatus.Active
            ? enrolment
            : throw new ApiException(409, "ENROLMENT_CANCELLED", $"Enrolment '{id}' is already cancelled.");
    }

    private Enrolment Save(string id, EnrolmentRequest request, EnrolmentStatus status) =>
        _enrolments[id] = new Enrolment
        {
            Id = id, TeamId = request.TeamId, ResourceId = request.ResourceId, Seats = request.Seats, Status = status
        };

    private async Task<T> Locked<T>(Func<Task<T>> action)
    {
        await _lock.WaitAsync();
        try { return await action(); }
        finally { _lock.Release(); }
    }

    /// <summary>
    /// Runs one gRPC call with a 3 second limit and turns a gRPC error into an HTTP status.
    /// If the service did not answer, we cannot know whether it applied the change, so we try to undo it.
    /// </summary>
    private static async Task<T> CallSeats<T>(
        Func<CallOptions, AsyncUnaryCall<T>> call, Func<CallOptions, Task>? undo = null)
    {
        try
        {
            return await call(Deadline());
        }
        catch (RpcException e)
        {
            var known = ToApiException(e);
            if (known is not null)
                throw known;

            if (undo is not null)
            {
                try { await undo(Deadline()); }
                catch (RpcException) { /* still down: nothing more to do */ }
            }
            throw new ApiException(503, "SEATS_SERVICE_UNAVAILABLE", "The Seats service did not answer. Nothing was changed.");
        }
    }

    private static CallOptions Deadline() => new(deadline: DateTime.UtcNow.AddSeconds(3));

    // The Seats service answered and said no. null means it did not answer.
    private static ApiException? ToApiException(RpcException e) => e.StatusCode switch
    {
        StatusCode.InvalidArgument => new ApiException(400, "INVALID_REQUEST", e.Status.Detail),
        StatusCode.NotFound => new ApiException(404, "RESOURCE_NOT_FOUND", e.Status.Detail),
        StatusCode.ResourceExhausted => new ApiException(409, "NOT_ENOUGH_SEATS", e.Status.Detail),
        StatusCode.AlreadyExists or StatusCode.FailedPrecondition => new ApiException(409, "CONFLICT", e.Status.Detail),
        _ => null
    };
}
