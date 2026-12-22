using System.Net;
using EnrolmentService;
using Grpc.Core;
using Seats.V1;
using SeatsService;
using Xunit;

namespace ScmTests;

/// <summary>Calls the Seats service directly with the generated client.</summary>
[Trait("Task", "2-gRPC")]
public class GrpcTests : TestBase
{
    private AsyncUnaryCall<ReserveReply> Reserve(string id, string course, int seats) =>
        Grpc.ReserveAsync(new ReserveRequest { ReservationId = id, ResourceId = course, Seats = seats });
    private AsyncUnaryCall<AdjustReply> Adjust(string id, string course, int seats) =>
        Grpc.AdjustAsync(new AdjustRequest { ReservationId = id, ResourceId = course, Seats = seats });
    private AsyncUnaryCall<ReleaseReply> Release(string id) =>
        Grpc.ReleaseAsync(new ReleaseRequest { ReservationId = id });

    private static async Task AssertStatus<T>(StatusCode expected, AsyncUnaryCall<T> call) =>
        Assert.Equal(expected, (await Assert.ThrowsAsync<RpcException>(async () => await call)).StatusCode);

    [Theory]
    [InlineData("4164-R1", 4184)]
    [InlineData("4164-R2", 4189)]
    [InlineData("4164-R3", 4194)]
    public async Task Availability_starts_with_my_capacities(string course, int capacity)
    {
        var reply = await Grpc.GetAvailabilityAsync(new AvailabilityRequest { ResourceId = course });
        Assert.Equal((capacity, capacity), (reply.Capacity, reply.Remaining));
    }

    [Fact]
    public async Task Reserve_adjust_and_release_change_the_remaining_seats()
    {
        Assert.Equal(4181, (await Reserve("X1", R1, 3)).Remaining);
        Assert.Equal(4179, (await Adjust("X1", R1, 5)).Remaining);
        Assert.Equal(4184, (await Release("X1")).Remaining);
    }

    [Fact]
    public async Task Invalid_requests_are_rejected_and_change_nothing()
    {
        await Reserve("X1", R1, 3);

        await AssertStatus(StatusCode.InvalidArgument, Reserve("X2", R1, 0));
        await AssertStatus(StatusCode.InvalidArgument, Reserve("", R1, 1));
        await AssertStatus(StatusCode.InvalidArgument, Adjust("X1", R1, -1));
        await AssertStatus(StatusCode.NotFound, Reserve("X2", "4164-R9", 1));
        await AssertStatus(StatusCode.NotFound, Adjust("X2", R1, 1));
        await AssertStatus(StatusCode.NotFound, Release("X2"));
        await AssertStatus(StatusCode.AlreadyExists, Reserve("X1", R1, 1));
        Assert.Equal(4181, await Remaining(R1));
    }

    [Fact]
    public async Task Second_release_is_refused_and_does_not_add_seats()
    {
        await Reserve("X1", R1, 3);
        await Reserve("X2", R1, 3);
        await Release("X1");

        await AssertStatus(StatusCode.FailedPrecondition, Release("X1"));
        await AssertStatus(StatusCode.FailedPrecondition, Adjust("X1", R1, 1));
        Assert.Equal(4181, await Remaining(R1));
    }
}

/// <summary>Here the courses are almost full: 4164-R1 has only 4 seats and 4164-R2 only 2.</summary>
[Trait("Task", "2-InsufficientCapacity")]
public class InsufficientCapacityTests() : TestBase([new Course(R1, 4), new Course(R2, 2)])
{
    [Fact]
    public async Task Create_is_409_when_not_enough_seats_are_left()
    {
        await Created("TEAM-A", R1, 3);

        await AssertError(await Post("TEAM-B", R1, 2), 409, "NOT_ENOUGH_SEATS");
        Assert.Equal(1, await Remaining(R1));

        await Created("TEAM-B", R1, 1); // exactly the last seat
        Assert.Equal(0, await Remaining(R1));
    }

    [Fact]
    public async Task Update_is_409_when_not_enough_seats_are_left()
    {
        var id = (await Created("TEAM-A", R1, 2)).Id;
        await Created("TEAM-B", R1, 1);

        await AssertError(await Put(id, "TEAM-A", R1, 4), 409, "NOT_ENOUGH_SEATS");
        await AssertError(await Put(id, "TEAM-A", R2, 3), 409, "NOT_ENOUGH_SEATS");
        Assert.Equal((R1, 2), ((await Get(id)).ResourceId, (await Get(id)).Seats));
        Assert.Equal((1, 2), (await Remaining(R1), await Remaining(R2)));

        Assert.Equal(HttpStatusCode.OK, (await Put(id, "TEAM-A", R1, 3)).StatusCode); // its own 2 + the last free one
        Assert.Equal(0, await Remaining(R1));
    }
}

/// <summary>The Seats service is stopped in the middle of the test and started again to check its data.</summary>
[Trait("Task", "2-gRPCFailure")]
public class GrpcFailureTests : TestBase
{
    [Fact]
    public async Task Create_update_and_cancel_are_503_and_change_nothing()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;
        await StopSeatsService();

        await AssertError(await Post("TEAM-B", R1, 2), 503, "SEATS_SERVICE_UNAVAILABLE");
        await AssertError(await Put(id, "TEAM-A", R1, 4), 503, "SEATS_SERVICE_UNAVAILABLE");
        await AssertError(await Delete(id), 503, "SEATS_SERVICE_UNAVAILABLE");
        await AssertError(await Send(HttpMethod.Post, "/api/admin/reset"), 503, "SEATS_SERVICE_UNAVAILABLE");

        var unchanged = await Get(id);
        Assert.Equal((3, EnrolmentStatus.Active), (unchanged.Seats, unchanged.Status));

        await StartSeatsService();
        await Task.Delay(1000); // service A tries to reconnect every half second
        Assert.Equal(4181, await Remaining(R1));
        await Created("TEAM-B", R1, 2); // the failed POST left no hidden enrolment for TEAM-B
        Assert.Equal(4179, await Remaining(R1));
    }
}
