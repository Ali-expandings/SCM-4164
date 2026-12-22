using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EnrolmentService;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Seats.V1;
using SeatsService;
using Xunit;

namespace ScmTests;

/// <summary>
/// Every test starts both real services on free local ports, with fresh data,
/// and talks to them over the network exactly like a real client.
/// </summary>
public abstract class TestBase : IAsyncLifetime
{
    protected const string R1 = "4164-R1", R2 = "4164-R2";
    protected const string Key = "key-used-only-by-the-automated-tests-0001";

    // A different first port per process, so two test runs at the same time do not collide.
    private static int _nextPort = 10000 + Environment.ProcessId % 100 * 200;
    private readonly int _httpPort = FreePort(), _soapPort = FreePort(), _grpcPort = FreePort();
    private readonly SeatStore _store;
    private WebApplication _seatsApp = null!, _enrolmentApp = null!;
    private GrpcChannel _channel = null!;

    protected HttpClient Http { get; } = new();
    protected Seats.V1.Seats.SeatsClient Grpc { get; private set; } = null!;
    protected static readonly AssignmentConfig Config = AssignmentConfig.Load();
    protected static int Limit => Config.MaxSeatsPerEnrolment;
    protected string RestUrl => $"http://localhost:{_httpPort}";
    protected string SoapUrl => $"http://localhost:{_soapPort}/soap/availability";
    protected Uri WsUrl => new($"ws://localhost:{_httpPort}/ws/seats");

    protected TestBase() : this(Config.Resources) { }
    protected TestBase(IEnumerable<Course> courses) => _store = new SeatStore(courses);

    public async Task InitializeAsync()
    {
        await StartSeatsService();
        _enrolmentApp = EnrolmentApp.Build([
            $"--HTTP_PORT={_httpPort}", $"--SOAP_PORT={_soapPort}",
            $"--SEATS_SERVICE_URL=http://localhost:{_grpcPort}", $"--JWT_KEY={Key}", "--Logging:LogLevel:Default=None"]);
        await _enrolmentApp.StartAsync();
        _channel = GrpcChannel.ForAddress($"http://localhost:{_grpcPort}");
        Grpc = new Seats.V1.Seats.SeatsClient(_channel);
    }

    public async Task DisposeAsync()
    {
        Http.Dispose();
        _channel.Dispose();
        await _enrolmentApp.DisposeAsync();
        await _seatsApp.DisposeAsync();
    }

    // Stop and start again with the same store: the service was unreachable, but its data is still there to check.
    protected async Task StopSeatsService() => await _seatsApp.DisposeAsync();
    protected async Task StartSeatsService()
    {
        _seatsApp = SeatsApp.Build([$"--GRPC_PORT={_grpcPort}", "--Logging:LogLevel:Default=None"], _store);
        await _seatsApp.StartAsync();
    }

    protected static string Token(string role, string key = Key, string issuer = EnrolmentApp.Issuer,
        string audience = EnrolmentApp.Audience, int minutes = 10) =>
        new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(minutes),
            Subject = new ClaimsIdentity([new Claim("sub", "test"), new Claim("role", role)]),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256)
        });

    /// <summary>Sends a REST request. token: null means no Authorization header; the default is an admin token.</summary>
    protected async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null, string? token = "admin")
    {
        var request = new HttpRequestMessage(method, RestUrl + path);
        if (body is not null)
            request.Content = body is string json ? new StringContent(json, Encoding.UTF8, "application/json") : JsonContent.Create(body);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token == "admin" ? Token("admin") : token);
        return await Http.SendAsync(request);
    }

    protected static object Body(string team, string course, int seats) => new { teamId = team, resourceId = course, seats };

    protected Task<HttpResponseMessage> Post(string team, string course, int seats) =>
        Send(HttpMethod.Post, "/api/enrolments", Body(team, course, seats));

    protected Task<HttpResponseMessage> Put(string id, string team, string course, int seats) =>
        Send(HttpMethod.Put, $"/api/enrolments/{id}", Body(team, course, seats));

    protected Task<HttpResponseMessage> Delete(string id) => Send(HttpMethod.Delete, $"/api/enrolments/{id}");

    protected async Task<Enrolment> Get(string id) =>
        (await (await Send(HttpMethod.Get, $"/api/enrolments/{id}")).Content.ReadFromJsonAsync<Enrolment>())!;

    protected async Task<Enrolment> Created(string team, string course, int seats)
    {
        var response = await Post(team, course, seats);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Enrolment>())!;
    }

    /// <summary>Asks the Seats service directly, so the tests do not trust what service A says.</summary>
    protected async Task<int> Remaining(string course) =>
        (await Grpc.GetAvailabilityAsync(new AvailabilityRequest { ResourceId = course })).Remaining;

    protected static async Task AssertError(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Code);
    }

    // ---- WebSocket helpers ----
    protected async Task<ClientWebSocket> Connect(string? token)
    {
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        if (token is not null)
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        try { await socket.ConnectAsync(WsUrl, CancellationToken.None); }
        catch (WebSocketException) { /* the test checks socket.HttpStatusCode */ }
        return socket;
    }

    protected static async Task<JsonElement> Ask(ClientWebSocket socket, string message)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);
        return await Receive(socket);
    }

    protected static Task<JsonElement> Subscribe(ClientWebSocket socket, string course) =>
        Ask(socket, $$"""{"action":"subscribe","resourceId":"{{course}}"}""");

    protected static async Task<JsonElement> Receive(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];
        var received = await socket.ReceiveAsync(buffer, timeout.Token);
        return JsonDocument.Parse(buffer.AsMemory(0, received.Count)).RootElement;
    }

    private static int FreePort()
    {
        while (true)
        {
            var port = Interlocked.Increment(ref _nextPort);
            try
            {
                using var listener = new TcpListener(IPAddress.IPv6Any, port);
                listener.Start();
                return port;
            }
            catch (SocketException) { /* in use, try the next one */ }
        }
    }
}

public record AssignmentConfig(int AssignmentNumber, string Project, string Namespace, Course[] Resources, int MaxSeatsPerEnrolment)
{
    public static AssignmentConfig Load() => JsonSerializer.Deserialize<AssignmentConfig>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "assignment-config.json")), JsonSerializerOptions.Web)!;
}
