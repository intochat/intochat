using System.Net;
using IntoChat.OS.Host.Boot;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Kernel;

/// <summary>
/// Loopback-only lifecycle control endpoints authenticated by the host's <see cref="IPresenceProof"/>
/// so <c>intochat --quit</c> can trigger a clean, journal-flushed shutdown without duplicating
/// presence-token readers or reading plaintext tokens from environment variables.
/// </summary>
public static class RuntimeShutdownEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/runtime").AllowAnonymous();

        group.MapGet("/status", (HttpContext http) =>
        {
            if (!IsLoopbackRequest(http))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var proof = http.RequestServices.GetService<IPresenceProof>();
            if (!HasValidPresenceProof(http.Request, proof))
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new RuntimeStatusPayload(
                Status: "running",
                Pid: Environment.ProcessId,
                UptimeMs: Environment.TickCount64));
        });

        group.MapPost("/shutdown", (
            HttpContext http,
            [FromServices] IHostApplicationLifetime lifetime,
            [FromServices] ILoggerFactory loggers) =>
        {
            if (!IsLoopbackRequest(http))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var proof = http.RequestServices.GetService<IPresenceProof>();
            if (!HasValidPresenceProof(http.Request, proof))
            {
                return Results.Unauthorized();
            }

            var logger = loggers.CreateLogger("IntoChat.OS.Kernel.Lifecycle");
            logger.LogInformation("Graceful kernel shutdown requested via authenticated loopback presence proof (PID {Pid}).", Environment.ProcessId);
            lifetime.StopApplication();

            return Results.Ok(new RuntimeShutdownPayload(
                Stopping: true,
                Pid: Environment.ProcessId));
        });

        // Bare-metal Sovereign OS power / reboot endpoint invoked over /run/intochat/kernel.sock by C++20 intochat.os/hardware (#934, #942).
        endpoints.MapPost("/system/v1/power", (
            HttpContext http,
            RuntimePowerActionRequest body,
            [FromServices] IHostApplicationLifetime lifetime,
            [FromServices] ILoggerFactory loggers) =>
        {
            if (!IsLoopbackRequest(http))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var supervisor = http.RequestServices.GetService<Pid1SignalAndShutdownSupervisor>();
            var action = (body.Action ?? "poweroff").Trim().ToLowerInvariant();
            if (action is not ("poweroff" or "reboot" or "reboot-update"))
            {
                return Results.BadRequest();
            }

            var intent = action switch
            {
                "reboot" => Pid1ExitIntent.Reboot,
                "reboot-update" => Pid1ExitIntent.RebootIntoUpdatedSlot,
                _ => Pid1ExitIntent.PowerOff,
            };
            supervisor?.RequestExitIntent(intent);

            var logger = loggers.CreateLogger("IntoChat.OS.Kernel.Lifecycle");
            logger.LogInformation("Sovereign OS power transition '{Action}' ({Intent}) initiated; draining Orleans & RelateDB.", action, intent);
            lifetime.StopApplication();

            return Results.Ok(new RuntimePowerActionResponse(Accepted: true, Intent: intent.ToString()));
        }).AllowAnonymous();
    }

    public static bool IsLoopbackRequest(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var remoteIp = http.Connection.RemoteIpAddress;
        return remoteIp is null || IPAddress.IsLoopback(remoteIp);
    }

    public static bool HasValidPresenceProof(HttpRequest request, IPresenceProof? proof)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (proof is null)
        {
            return false;
        }

        var candidate = ExtractCandidateToken(request);
        return !string.IsNullOrEmpty(candidate) && proof.MatchesHeader(candidate);
    }

    private static string? ExtractCandidateToken(HttpRequest request)
    {
        if (request.Headers.TryGetValue(PresenceProof.LegacyHeaderName, out var direct) && direct.Count == 1)
        {
            var token = direct[0]?.Trim();
            if (!string.IsNullOrEmpty(token))
            {
                return token;
            }
        }

        if (request.Headers.TryGetValue(PresenceProof.HeaderName, out var canonical) && canonical.Count == 1)
        {
            var token = canonical[0]?.Trim();
            if (!string.IsNullOrEmpty(token))
            {
                return token;
            }
        }

        if (request.Headers.TryGetValue("Authorization", out var authHeader) && authHeader.Count == 1)
        {
            var raw = authHeader[0]?.Trim();
            const string BearerPrefix = "Bearer ";
            if (raw is not null && raw.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var bearer = raw[BearerPrefix.Length..].Trim();
                if (!string.IsNullOrEmpty(bearer))
                {
                    return bearer;
                }
            }
        }

        return null;
    }

    public sealed record RuntimeStatusPayload(string Status, int Pid, long UptimeMs);

    public sealed record RuntimeShutdownPayload(bool Stopping, int Pid);

    public sealed record RuntimePowerActionRequest(string? Action);

    public sealed record RuntimePowerActionResponse(bool Accepted, string Intent);
}
