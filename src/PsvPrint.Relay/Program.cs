using System.Net;
using System.Net.WebSockets;
using PsvPrint.Relay;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<RelayHub>();
var app = builder.Build();

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(20)
});

app.MapGet("/healthz", () => Results.Ok(new { status = "ready" }));

app.Map("/relay", async (HttpContext context, RelayHub relay) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("WebSocket upgrade required.");
        return;
    }

    var remoteAddress = context.Connection.RemoteIpAddress;
    var isLoopback = remoteAddress is not null && IPAddress.IsLoopback(remoteAddress);
    if (!context.Request.IsHttps && !isLoopback)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Remote relay connections must use TLS.");
        return;
    }

    var token = GetBearerToken(context.Request.Headers["Authorization"].ToString());
    if (token is null || !RelayHub.IsValidPairToken(token))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    var roleValue = context.Request.Query["role"].ToString();
    var role = roleValue switch
    {
        "host" => RelayPeerRole.Host,
        "client" => RelayPeerRole.Client,
        _ => (RelayPeerRole?)null
    };

    if (role is null)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Role must be host or client.");
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    try
    {
        await relay.JoinAsync(token, role.Value, socket, context.RequestAborted);
    }
    catch (TimeoutException)
    {
        if (socket.State == WebSocketState.Open)
        {
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Pairing peer did not connect in time.", CancellationToken.None);
        }
    }
    catch (InvalidOperationException)
    {
        if (socket.State == WebSocketState.Open)
        {
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Pair slot is already occupied.", CancellationToken.None);
        }
    }
    catch (OperationCanceledException)
    {
        // The WebSocket request was closed by its peer.
    }
});

app.Run();

static string? GetBearerToken(string authorization)
{
    const string prefix = "Bearer ";
    if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    {
        return null;
    }

    var token = authorization[prefix.Length..].Trim();
    return token.Length == 0 ? null : token;
}
