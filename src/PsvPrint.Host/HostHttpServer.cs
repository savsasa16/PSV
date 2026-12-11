using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using PsvPrint.Host.Jobs;
using PsvPrint.Host.Pairing;
using PsvPrint.Protocol;

namespace PsvPrint.Host;

public sealed class HostHttpServer : IAsyncDisposable
{
    private readonly HostController _controller;
    private WebApplication? _application;
    private X509Certificate2? _certificate;

    public HostHttpServer(HostController controller) => _controller = controller;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_application is not null)
        {
            return;
        }

        var certificate = _controller.Certificate;
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(HostHttpServer).Assembly.FullName
            });
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = 16 * 1024;
                options.ListenAnyIP(ProtocolConstants.HostPort, listen => listen.UseHttps(certificate));
            });
            app = builder.Build();
            app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

            app.MapGet("/api/info", () => Results.Ok(new HostInformation(
            _controller.HostId,
            _controller.HostName,
            _controller.AgreementPublicKey,
            _controller.CertificateThumbprint)));

                        app.MapPost("/api/pair/request", async (HttpContext context, ConnectionRequest request) =>
            {
                try
                {
                    return Results.Ok(await _controller.RequestConnectionAsync(request,
                        context.Connection.RemoteIpAddress ?? IPAddress.None, context.RequestAborted));
                }
                catch (InvalidOperationException exception)
                { return Results.Json(new { error = exception.Message }, statusCode: StatusCodes.Status429TooManyRequests); }
                catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException or InvalidDataException or NullReferenceException)
                { return Results.BadRequest(new { error = "Client identity is invalid." }); }
            });
app.Map("/api/print", async context =>
            {
                if (!context.WebSockets.IsWebSocketRequest || !context.Request.IsHttps)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                var token = GetBearerToken(context.Request.Headers.Authorization.ToString());
                if (token is null || !_controller.TryGetClientByToken(token, out var client) || client is null)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }

                using var socket = await context.WebSockets.AcceptWebSocketAsync();
                var handler = new HostPrintSocketHandler(
                    _controller.HostId,
                    _controller.AgreementPrivateKey,
                    _controller.PrintQueue,
                    () => _controller.PrinterName);
                try
                {
                    await handler.HandleAsync(socket, client, context.RequestAborted);
                }
                catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException)
                {
                    // The job is retried by the client if the connection is interrupted.
                }
            });

            _certificate = certificate;
            _application = app;
            await app.StartAsync(cancellationToken);
        }
        catch
        {
            if (app is not null)
            {
                try { await app.DisposeAsync(); }
                catch { }
            }
            certificate.Dispose();
            _application = null;
            _certificate = null;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_application is not null)
            {
                await _application.StopAsync();
                await _application.DisposeAsync();
            }
        }
        finally
        {
            _certificate?.Dispose();
            _certificate = null;
            _application = null;
        }
    }

    private static string? GetBearerToken(string authorization)
    {
        const string prefix = "Bearer ";
        return authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[prefix.Length..].Trim()
            : null;
    }
}

