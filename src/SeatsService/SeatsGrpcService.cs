using Grpc.Core;
using Seats.V1;

namespace SeatsService;

/// <summary>gRPC server. It only translates between the .proto messages and SeatStore.</summary>
internal class SeatsGrpcService(SeatStore store) : Seats.V1.Seats.SeatsBase
{
    public override Task<AvailabilityReply> GetAvailability(AvailabilityRequest request, ServerCallContext context) => Run(() =>
    {
        var (capacity, remaining) = store.GetAvailability(request.ResourceId);
        return new AvailabilityReply { ResourceId = request.ResourceId, Capacity = capacity, Remaining = remaining };
    });

    public override Task<ReserveReply> Reserve(ReserveRequest request, ServerCallContext context) => Run(() =>
        new ReserveReply { Remaining = store.Reserve(request.ReservationId, request.ResourceId, request.Seats) });

    public override Task<AdjustReply> Adjust(AdjustRequest request, ServerCallContext context) => Run(() =>
    {
        var (remaining, previous) = store.Adjust(request.ReservationId, request.ResourceId, request.Seats);
        return new AdjustReply { Remaining = remaining, PreviousResourceRemaining = previous };
    });

    public override Task<ReleaseReply> Release(ReleaseRequest request, ServerCallContext context) => Run(() =>
        new ReleaseReply { Remaining = store.Release(request.ReservationId) });

    public override Task<ResetReply> Reset(ResetRequest request, ServerCallContext context) => Run(() =>
    {
        store.Reset();
        return new ResetReply();
    });

    private static Task<T> Run<T>(Func<T> action)
    {
        try
        {
            return Task.FromResult(action());
        }
        catch (SeatException e)
        {
            throw new RpcException(new Status(ToStatusCode(e.Error), e.Message));
        }
    }

    private static StatusCode ToStatusCode(SeatError error) => error switch
    {
        SeatError.InvalidRequest => StatusCode.InvalidArgument,
        SeatError.UnknownResource or SeatError.UnknownReservation => StatusCode.NotFound,
        SeatError.AlreadyExists => StatusCode.AlreadyExists,
        SeatError.AlreadyReleased => StatusCode.FailedPrecondition,
        SeatError.NotEnoughSeats => StatusCode.ResourceExhausted,
        _ => StatusCode.Internal
    };
}
