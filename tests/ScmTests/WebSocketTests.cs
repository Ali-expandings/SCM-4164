using System.Text.Json;
using Xunit;

namespace ScmTests;

[Trait("Task", "4-WebSocket")]
public class WebSocketTests : TestBase
{
    private static void AssertEvent(JsonElement message, string eventType, string id, string course, int remaining)
    {
        Assert.Equal("event", message.GetProperty("type").GetString());
        Assert.Equal(eventType, message.GetProperty("eventType").GetString());
        Assert.Equal(id, message.GetProperty("transactionId").GetString());
        Assert.Equal(course, message.GetProperty("resourceId").GetString());
        Assert.Equal(remaining, message.GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task Create_update_and_cancel_are_notified_on_one_open_connection()
    {
        using var socket = await Connect(Token("user"));
        var ack = await Subscribe(socket, R1);
        Assert.Equal(("ack", R1), (ack.GetProperty("type").GetString(), ack.GetProperty("resourceId").GetString()));

        var id = (await Created("TEAM-A", R1, 3)).Id;
        AssertEvent(await Receive(socket), "ENROLMENT_CREATED", id, R1, 4181);
        await Put(id, "TEAM-A", R1, 4);
        AssertEvent(await Receive(socket), "ENROLMENT_UPDATED", id, R1, 4180);
        await Delete(id);
        AssertEvent(await Receive(socket), "ENROLMENT_CANCELLED", id, R1, 4184);
    }

    [Theory]
    [InlineData("not json", "INVALID_JSON")]
    [InlineData("""{"action":"dance","resourceId":"4164-R1"}""", "UNKNOWN_ACTION")]
    [InlineData("""{"action":"subscribe"}""", "INVALID_REQUEST")]
    [InlineData("""{"action":"subscribe","resourceId":"4164-R9"}""", "RESOURCE_NOT_FOUND")]
    public async Task Bad_message_gets_an_error_and_the_connection_stays_open(string message, string code)
    {
        using var socket = await Connect(Token("user"));

        var error = await Ask(socket, message);
        Assert.Equal(("error", code), (error.GetProperty("type").GetString(), error.GetProperty("code").GetString()));
        Assert.Equal("ack", (await Subscribe(socket, R1)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Other_courses_and_failed_requests_are_not_notified()
    {
        using var socket = await Connect(Token("user"));
        await Subscribe(socket, R1);

        await Created("TEAM-A", R2, 1);           // another course
        await Post("TEAM-A", R1, Limit + 1);      // rejected
        var id = (await Created("TEAM-B", R1, 1)).Id;

        // The first message that arrives is TEAM-B's, so nothing was sent for the two before it.
        AssertEvent(await Receive(socket), "ENROLMENT_CREATED", id, R1, 4183);
    }

    [Fact]
    public async Task Moving_to_another_course_notifies_both_courses()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;
        using var socket = await Connect(Token("user"));
        await Subscribe(socket, R1);
        await Subscribe(socket, R2);

        await Put(id, "TEAM-A", R2, 2);
        AssertEvent(await Receive(socket), "ENROLMENT_UPDATED", id, R2, 4187);
        AssertEvent(await Receive(socket), "ENROLMENT_UPDATED", id, R1, 4184);
    }
}
