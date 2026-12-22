using System.Net;
using System.Net.Http.Json;
using EnrolmentService;
using Xunit;

namespace ScmTests;

[Trait("Task", "1-REST")]
public class RestTests : TestBase
{
    [Fact]
    public void Config_has_my_assignment_values()
    {
        Assert.Equal(4164, Config.AssignmentNumber);
        Assert.Equal("scm-4164", Config.Namespace);
        Assert.Equal([("4164-R1", 4184), ("4164-R2", 4189), ("4164-R3", 4194)], Config.Resources.Select(r => (r.Id, r.Capacity)));
        Assert.Equal(5, Config.MaxSeatsPerEnrolment);
    }

    [Fact]
    public async Task Create_returns_201_with_location_and_takes_the_seats()
    {
        var response = await Post("TEAM-A", R1, 3);
        var enrolment = (await response.Content.ReadFromJsonAsync<Enrolment>())!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith($"/api/enrolments/{enrolment.Id}", response.Headers.Location!.ToString());
        Assert.Equal(EnrolmentStatus.Active, enrolment.Status);
        Assert.Equal(4181, await Remaining(R1));
    }

    [Fact]
    public async Task Get_returns_the_enrolment_and_404_for_an_unknown_id()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;

        var found = await Get(id);
        Assert.Equal(("TEAM-A", R1, 3), (found.TeamId, found.ResourceId, found.Seats));
        await AssertError(await Send(HttpMethod.Get, "/api/enrolments/ENR-none"), 404, "ENROLMENT_NOT_FOUND");
    }

    [Theory]
    [InlineData(5, 4179)] // more seats
    [InlineData(1, 4183)] // fewer seats
    public async Task Update_changes_the_seats(int seats, int expectedRemaining)
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;

        Assert.Equal(HttpStatusCode.OK, (await Put(id, "TEAM-A", R1, seats)).StatusCode);
        Assert.Equal(seats, (await Get(id)).Seats);
        Assert.Equal(expectedRemaining, await Remaining(R1));
    }

    [Fact]
    public async Task Update_can_move_the_enrolment_to_another_course()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;

        Assert.Equal(HttpStatusCode.OK, (await Put(id, "TEAM-A", R2, 2)).StatusCode);
        Assert.Equal(4184, await Remaining(R1));
        Assert.Equal(4187, await Remaining(R2));
    }

    [Fact]
    public async Task Delete_cancels_and_gives_the_seats_back_only_once()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;
        await Created("TEAM-B", R1, 2);

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(id)).StatusCode);
        Assert.Equal(EnrolmentStatus.Cancelled, (await Get(id)).Status);
        Assert.Equal(4182, await Remaining(R1));

        await AssertError(await Delete(id), 409, "ENROLMENT_CANCELLED");
        Assert.Equal(4182, await Remaining(R1));
    }

    [Fact]
    public async Task Update_and_delete_return_404_for_an_unknown_id_and_409_after_cancel()
    {
        await AssertError(await Put("ENR-none", "TEAM-A", R1, 1), 404, "ENROLMENT_NOT_FOUND");
        await AssertError(await Delete("ENR-none"), 404, "ENROLMENT_NOT_FOUND");

        var id = (await Created("TEAM-A", R1, 3)).Id;
        await Delete(id);
        await AssertError(await Put(id, "TEAM-A", R1, 1), 409, "ENROLMENT_CANCELLED");
        Assert.Equal(4184, await Remaining(R1));
    }

    [Theory]
    [InlineData("""{"teamId":"TEAM-A","resourceId":"4164-R1","seats":0}""")]
    [InlineData("""{"teamId":"TEAM-A","resourceId":"4164-R1","seats":-1}""")]
    [InlineData("""{"teamId":"TEAM-A","resourceId":"4164-R1","seats":"three"}""")]
    [InlineData("""{"teamId":"TEAM-A","resourceId":"4164-R1"}""")]
    [InlineData("""{"teamId":"bad name!","resourceId":"4164-R1","seats":1}""")]
    [InlineData("""{"resourceId":"4164-R1","seats":1}""")]
    [InlineData("""{"teamId":"TEAM-A","seats":1}""")]
    [InlineData("not json")]
    [InlineData("")]
    public async Task Invalid_body_is_400_on_create_and_update(string json)
    {
        var id = (await Created("TEAM-Z", R1, 2)).Id;

        await AssertError(await Send(HttpMethod.Post, "/api/enrolments", json), 400, "INVALID_REQUEST");
        await AssertError(await Send(HttpMethod.Put, $"/api/enrolments/{id}", json), 400, "INVALID_REQUEST");
        Assert.Equal(4182, await Remaining(R1));
    }

    [Fact]
    public async Task Unknown_course_is_404_on_create_and_update()
    {
        await AssertError(await Post("TEAM-A", "4164-R9", 1), 404, "RESOURCE_NOT_FOUND");

        var id = (await Created("TEAM-A", R1, 3)).Id;
        await AssertError(await Put(id, "TEAM-A", "4164-R9", 1), 404, "RESOURCE_NOT_FOUND");
        Assert.Equal((R1, 3), ((await Get(id)).ResourceId, (await Get(id)).Seats));
        Assert.Equal(4181, await Remaining(R1));
    }

    [Fact]
    public async Task Reset_restores_the_initial_data_in_both_services()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Post, "/api/admin/reset")).StatusCode);
        Assert.Equal(4184, await Remaining(R1));
        await AssertError(await Send(HttpMethod.Get, $"/api/enrolments/{id}"), 404, "ENROLMENT_NOT_FOUND");
    }

    [Fact]
    public async Task Swagger_has_request_and_response_examples()
    {
        var json = await Http.GetStringAsync($"{RestUrl}/swagger/v1/swagger.json");
        Assert.Contains("\"example\": \"TEAM-A\"", json);
        Assert.Contains("\"example\": \"ENR-5f0c2a9b\"", json);
        Assert.Contains("\"example\": \"SEAT_LIMIT_EXCEEDED\"", json);
    }
}
