using System.Net;
using IntoChat.Boot.Contracts;
using IntoChat.Host.Http;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Identity.Accounts;
using IntoChat.Sdk.Identity;
using Microsoft.AspNetCore.Mvc;

namespace IntoChat.Kernel;

public sealed class LoopbackPresenceFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!RuntimeShutdownEndpoints.IsLoopbackRequest(context.HttpContext))
        {
            return ValueTask.FromResult<object?>(Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        var proof = context.HttpContext.RequestServices.GetService<IPresenceProof>();
        if (!RuntimeShutdownEndpoints.HasValidPresenceProof(context.HttpContext.Request, proof))
        {
            return ValueTask.FromResult<object?>(Results.Unauthorized());
        }

        return next(context);
    }
}

public static class RuntimeShutdownEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = endpoints.MapGroup("/runtime")
            .AllowAnonymous()
            .AddEndpointFilter<LoopbackPresenceFilter>();
        _ = group.MapGet("/status", HandleStatus);
        _ = group.MapPost("/shutdown", HandleShutdown);
    }

    private static readonly string[] ForwardingHeaders =
    [
        "X-Forwarded-For",
        "Forwarded",
        "X-Real-IP",
        "CF-Connecting-IP",
        "X-Original-For",
    ];

    public static bool IsLoopbackRequest(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        foreach (var header in ForwardingHeaders)
        {
            if (http.Request.Headers.ContainsKey(header))
            {
                return false;
            }
        }

        var remoteIp = http.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return http.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true, Peer: { } peer }
                && UnixSocketPeerCredentials.CurrentProcessUserId() is { } currentUid
                && peer.UserId == currentUid;
        }

        var normalized = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
        return IPAddress.IsLoopback(normalized);
    }

    public static bool HasValidPresenceProof(HttpRequest request, IPresenceProof? proof)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (proof is null) { return false; }
        var candidate = ExtractCandidateToken(request);
        return !string.IsNullOrEmpty(candidate) && proof.MatchesHeader(candidate);
    }

    private static IResult HandleStatus()
        => Results.Ok(new RuntimeStatusPayload("running", Environment.ProcessId, Environment.TickCount64));

    private static IResult HandleShutdown(
        [FromServices] IHostApplicationLifetime lifetime,
        [FromServices] ILoggerFactory loggers)
    {
        loggers.CreateLogger("IntoChat.Kernel.Lifecycle").LogInformation(
            "Graceful kernel shutdown requested via authenticated loopback presence proof (PID {Pid}).", Environment.ProcessId);
        lifetime.StopApplication();
        return Results.Ok(new RuntimeShutdownPayload(Stopping: true, Pid: Environment.ProcessId));
    }

    private static string? ExtractCandidateToken(HttpRequest request)
        => TrySingleHeader(request, PresenceProof.LegacyHeaderName)
            ?? TrySingleHeader(request, PresenceProof.HeaderName)
            ?? TryBearerToken(request);

    private static string? TrySingleHeader(HttpRequest request, string headerName)
    {
        if (request.Headers.TryGetValue(headerName, out var values) && values.Count == 1)
        {
            var token = values[0]?.Trim();
            if (!string.IsNullOrEmpty(token)) { return token; }
        }

        return null;
    }

    private static string? TryBearerToken(HttpRequest request)
    {
        const string BearerPrefix = "Bearer ";
        if (TrySingleHeader(request, "Authorization") is { } raw && raw.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var bearer = raw[BearerPrefix.Length..].Trim();
            if (!string.IsNullOrEmpty(bearer)) { return bearer; }
        }

        return null;
    }

    public sealed record RuntimeStatusPayload(string Status, int Pid, long UptimeMs);
    public sealed record RuntimeShutdownPayload(bool Stopping, int Pid);
}
