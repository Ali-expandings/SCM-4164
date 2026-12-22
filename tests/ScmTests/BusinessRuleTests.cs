using System.Net;
using Xunit;

namespace ScmTests;

/// <summary>One active enrolment per team per course; no more than the configured seats (5) per enrolment.</summary>
[Trait("Task", "1-BusinessRule")]
public class BusinessRuleTests : TestBase
{
    [Fact]
    public async Task Create_with_exactly_the_limit_is_accepted()
    {
        await Created("TEAM-A", R1, Limit);
        Assert.Equal(4184 - Limit, await Remaining(R1));
    }

    [Fact]
    public async Task Create_with_one_more_than_the_limit_is_rejected()
    {
        await AssertError(await Post("TEAM-A", R1, Limit + 1), 422, "SEAT_LIMIT_EXCEEDED");
        Assert.Equal(4184, await Remaining(R1));
    }

    [Fact]
    public async Task Update_to_the_limit_is_accepted_and_one_more_is_rejected()
    {
        var id = (await Created("TEAM-A", R1, 1)).Id;

        Assert.Equal(HttpStatusCode.OK, (await Put(id, "TEAM-A", R1, Limit)).StatusCode);
        await AssertError(await Put(id, "TEAM-A", R1, Limit + 1), 422, "SEAT_LIMIT_EXCEEDED");
        Assert.Equal(Limit, (await Get(id)).Seats);
        Assert.Equal(4184 - Limit, await Remaining(R1));
    }

    [Theory]
    [InlineData("TEAM-A")]
    [InlineData("team-a")] // same team, different letter case
    public async Task Second_active_enrolment_on_the_same_course_is_rejected(string sameTeam)
    {
        await Created("TEAM-A", R1, 2);

        await AssertError(await Post(sameTeam, R1, 1), 409, "DUPLICATE_ENROLMENT");
        Assert.Equal(4182, await Remaining(R1));
    }

    [Fact]
    public async Task Same_team_on_another_course_and_another_team_on_the_same_course_are_accepted()
    {
        await Created("TEAM-A", R1, 2);
        await Created("TEAM-A", R2, 2);
        await Created("TEAM-B", R1, 2);
    }

    [Fact]
    public async Task Team_can_enrol_again_after_cancelling()
    {
        await Delete((await Created("TEAM-A", R1, 2)).Id);
        await Created("TEAM-A", R1, 4);
        Assert.Equal(4180, await Remaining(R1));
    }

    [Fact]
    public async Task Update_cannot_create_a_duplicate_by_moving_course_or_changing_team()
    {
        await Created("TEAM-A", R1, 2);
        var onR2 = (await Created("TEAM-A", R2, 3)).Id;
        var teamB = (await Created("TEAM-B", R1, 1)).Id;

        await AssertError(await Put(onR2, "TEAM-A", R1, 3), 409, "DUPLICATE_ENROLMENT");
        await AssertError(await Put(teamB, "TEAM-A", R1, 1), 409, "DUPLICATE_ENROLMENT");
        Assert.Equal(R2, (await Get(onR2)).ResourceId);
        Assert.Equal("TEAM-B", (await Get(teamB)).TeamId);
        Assert.Equal((4181, 4186), (await Remaining(R1), await Remaining(R2)));
    }

    [Fact]
    public async Task Ten_requests_at_the_same_time_create_only_one_enrolment()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Post("TEAM-A", R1, 1)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(4183, await Remaining(R1));
    }
}
