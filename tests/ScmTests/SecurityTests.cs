using System.Net;
using System.Net.WebSockets;
using Xunit;

namespace ScmTests;

[Trait("Task", "5-Security")]
public class SecurityTests : TestBase
{
    // Only the reason is a test parameter, so no token is ever printed in a test log.
    public static TheoryData<string> BadTokens => ["missing", "not a token", "wrong signature", "expired", "wrong issuer", "wrong audience"];

    private static string? BadToken(string reason) => reason switch
    {
        "missing" => null,
        "not a token" => "abc.def.ghi",
        "wrong signature" => Token("admin", key: "another-key-that-the-service-does-not-know"),
        "expired" => Token("admin", minutes: -1),
        "wrong issuer" => Token("admin", issuer: "somebody-else"),
        "wrong audience" => Token("admin", audience: "another-api"),
        _ => throw new ArgumentException(reason)
    };

    [Theory, MemberData(nameof(BadTokens))]
    public async Task Bad_token_is_401_on_every_REST_operation(string reason)
    {
        var token = BadToken(reason);
        var id = (await Created("TEAM-A", R1, 3)).Id;
        var body = Body("TEAM-B", R1, 1);

        foreach (var response in new[]
        {
            await Send(HttpMethod.Post, "/api/enrolments", body, token),
            await Send(HttpMethod.Get, $"/api/enrolments/{id}", null, token),
            await Send(HttpMethod.Put, $"/api/enrolments/{id}", body, token),
            await Send(HttpMethod.Delete, $"/api/enrolments/{id}", null, token)
        })
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{reason}: {response.StatusCode}");
        Assert.Equal(4181, await Remaining(R1));
    }

    [Theory, MemberData(nameof(BadTokens))]
    public async Task Bad_token_is_401_on_the_WebSocket_handshake(string reason)
    {
        var token = BadToken(reason);
        using var socket = await Connect(token);
        Assert.True(socket.HttpStatusCode == HttpStatusCode.Unauthorized, $"{reason}: {socket.HttpStatusCode}");
        Assert.NotEqual(WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task User_can_create_and_read_but_gets_403_on_put_delete_and_reset()
    {
        var user = Token("user");
        var created = await Send(HttpMethod.Post, "/api/enrolments", Body("TEAM-A", R1, 3), user);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = created.Headers.Location!.AbsolutePath;
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, path, null, user)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, path, Body("TEAM-A", R1, 1), user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Delete, path, null, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/admin/reset", null, user)).StatusCode);
        Assert.Equal(4181, await Remaining(R1));
    }

    [Fact]
    public async Task Admin_can_put_and_delete()
    {
        var id = (await Created("TEAM-A", R1, 3)).Id;
        Assert.Equal(HttpStatusCode.OK, (await Put(id, "TEAM-A", R1, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(id)).StatusCode);
    }

    [Fact]
    public void Service_refuses_to_start_without_a_secret()
    {
        Assert.Throws<InvalidOperationException>(() => EnrolmentApp.Build(["--JWT_KEY=short"]));
    }
}
