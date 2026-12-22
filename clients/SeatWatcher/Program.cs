// Console WebSocket client. It subscribes to one or more courses and prints everything it receives
// on the same open connection, until Ctrl+C (or --seconds N).
//
//   TOKEN=$(scripts/token.sh user) dotnet run --project clients/SeatWatcher -- 4164-R1 4164-R2
//
// Environment: TOKEN (JWT), WS_URL (default ws://localhost:8080/ws/seats)

using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

var url = Environment.GetEnvironmentVariable("WS_URL") ?? "ws://localhost:8080/ws/seats";
var token = Environment.GetEnvironmentVariable("TOKEN");
var secondsAt = Array.IndexOf(args, "--seconds");
var courses = secondsAt < 0 ? args : args[..secondsAt];

using var stop = new CancellationTokenSource();
if (secondsAt >= 0)
    stop.CancelAfter(TimeSpan.FromSeconds(int.Parse(args[secondsAt + 1])));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

using var socket = new ClientWebSocket();
if (!string.IsNullOrEmpty(token))
    socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");

try
{
    await socket.ConnectAsync(new Uri(url), stop.Token);
}
catch (WebSocketException e)
{
    Print($"handshake refused: {e.Message}");
    return 1;
}
Print($"connected to {url}");

foreach (var course in courses)
{
    var message = JsonSerializer.Serialize(new { action = "subscribe", resourceId = course });
    Print($"--> {message}");
    await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, stop.Token);
}

var buffer = new byte[4096];
try
{
    while (true)
    {
        var received = await socket.ReceiveAsync(buffer, stop.Token);
        if (received.MessageType == WebSocketMessageType.Close)
            break;
        Print($"<-- {Encoding.UTF8.GetString(buffer, 0, received.Count)}");
    }
}
catch (OperationCanceledException) { }
catch (WebSocketException) { }
Print("connection closed");
return 0;

static void Print(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");
