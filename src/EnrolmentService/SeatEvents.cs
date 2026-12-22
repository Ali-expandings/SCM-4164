using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace EnrolmentService;

/// <summary>
/// WebSocket endpoint. Client sends {"action":"subscribe","resourceId":"4164-R1"} and gets an ack or an error.
/// After that it receives one JSON event for every change on that course, on the same connection.
/// </summary>
public class SeatEvents(IHostApplicationLifetime lifetime)
{
    private const int MaxMessageBytes = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record ClientMessage(string? Action, string? ResourceId);

    /// <summary>One open connection: the courses it follows and the messages waiting to be sent to it.</summary>
    private class Connection
    {
        public ConcurrentDictionary<string, bool> Courses { get; } = new();
        // If a client reads too slowly, its oldest messages are dropped instead of blocking everybody.
        public Channel<object> Outbox { get; } = Channel.CreateBounded<object>(
            new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
    }

    private readonly ConcurrentDictionary<Connection, bool> _connections = new();

    /// <summary>Called by EnrolmentManager after a successful create, update or cancel.</summary>
    public void Publish(string eventType, string transactionId, string resourceId, int remaining)
    {
        foreach (var connection in _connections.Keys)
            if (connection.Courses.ContainsKey(resourceId))
                connection.Outbox.Writer.TryWrite(new { type = "event", eventType, transactionId, resourceId, remaining });
    }

    public async Task Handle(HttpContext context, EnrolmentManager manager)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        var connection = new Connection();
        _connections[connection] = true;
        var sending = SendLoop(socket, connection, stop.Token);
        try
        {
            while (await ReadMessage(socket, stop.Token) is { } text)
                connection.Outbox.Writer.TryWrite(await Answer(text, connection, manager));
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The client disappeared or the service is stopping.
        }
        finally
        {
            _connections.TryRemove(connection, out _);
            connection.Outbox.Writer.Complete();
            await sending;
        }
    }

    private static async Task<object> Answer(string text, Connection connection, EnrolmentManager manager)
    {
        ClientMessage? message;
        try { message = JsonSerializer.Deserialize<ClientMessage>(text, Json); }
        catch (JsonException) { return Error("INVALID_JSON", "The message is not valid JSON."); }

        if (message?.Action != "subscribe")
            return Error("UNKNOWN_ACTION", "action must be \"subscribe\".");
        if (string.IsNullOrWhiteSpace(message.ResourceId))
            return Error("INVALID_REQUEST", "resourceId is required.");

        try
        {
            var availability = await manager.GetAvailability(message.ResourceId); // also proves that the course exists
            connection.Courses[message.ResourceId] = true;
            return new { type = "ack", action = "subscribe", resourceId = message.ResourceId, remaining = availability.Remaining };
        }
        catch (ApiException e) { return Error(e.Code, e.Message); }
    }

    private static object Error(string code, string message) => new { type = "error", code, message };

    /// <summary>Returns the next text message, or null when the client closes.</summary>
    private static async Task<string?> ReadMessage(WebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[MaxMessageBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), stop);
            if (part.MessageType == WebSocketMessageType.Close)
                return null;
            length += part.Count;
            if (part.EndOfMessage)
                return Encoding.UTF8.GetString(buffer, 0, length);
        }
        return null; // too long: close the connection
    }

    // The only place that writes to the socket, so two messages never mix.
    private static async Task SendLoop(WebSocket socket, Connection connection, CancellationToken stop)
    {
        try
        {
            await foreach (var message in connection.Outbox.Reader.ReadAllAsync(stop))
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json), WebSocketMessageType.Text, true, stop);
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, stop);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // Nobody is listening any more.
        }
    }
}
