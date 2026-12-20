using System.Net;
using System.Runtime.InteropServices;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Kernel;

public static class RuntimeShutdownEndpoints
{
    private const int LinuxRebootCmdRestart = 0x01234567;
    private const int LinuxRebootCmdPowerOff = 0x4321FEDC;

    private static volatile string? s_pendingPid1PowerIntent;

    public static string? ConsumePendingPid1PowerIntent()
    {
        var explicitIntent = Interlocked.Exchange(ref s_pendingPid1PowerIntent, null);
        if (!string.IsNullOrWhiteSpace(explicitIntent))
        {
            return explicitIntent;
        }

        var envIntent = Environment.GetEnvironmentVariable("INTOCHAT_PENDING_POWER_INTENT");
        Environment.SetEnvironmentVariable("INTOCHAT_PENDING_POWER_INTENT", null);
        return envIntent;
    }

    public static void ExecutePid1PowerSyscallIfLinux(string? powerIntent)
    {
        if (!OperatingSystem.IsLinux() || Environment.ProcessId != 1)
        {
            return;
        }

        LibcSync();
        var cmd = string.Equals(powerIntent, "Reboot", StringComparison.Ordinal)
            || string.Equals(powerIntent, "RebootIntoUpdatedSlot", StringComparison.Ordinal)
            ? LinuxRebootCmdRestart
            : LinuxRebootCmdPowerOff;
        _ = LibcReboot(cmd);
    }

    [DllImport("libc", EntryPoint = "sync", ExactSpelling = true)]
    private static extern void LibcSync();

    [DllImport("libc", EntryPoint = "reboot", SetLastError = true, ExactSpelling = true)]
    private static extern int LibcReboot(int cmd);
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = endpoints.MapGroup("/runtime").AllowAnonymous();
        _ = group.MapGet("/status", HandleStatus);
        _ = group.MapPost("/shutdown", HandleShutdown);
        _ = endpoints.MapPost("/system/v1/power", HandlePower).AllowAnonymous();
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
        if (proof is null) { return false; }
        var candidate = ExtractCandidateToken(request);
        return !string.IsNullOrEmpty(candidate) && proof.MatchesHeader(candidate);
    }

    private static IResult HandleStatus(HttpContext http)
    {
        if (!IsLoopbackRequest(http)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (!HasValidPresenceProof(http.Request, http.RequestServices.GetService<IPresenceProof>())) { return Results.Unauthorized(); }
        return Results.Ok(new RuntimeStatusPayload("running", Environment.ProcessId, Environment.TickCount64));
    }

    private static IResult HandleShutdown(
        HttpContext http,
        [FromServices] IHostApplicationLifetime lifetime,
        [FromServices] ILoggerFactory loggers)
    {
        if (!IsLoopbackRequest(http)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (!HasValidPresenceProof(http.Request, http.RequestServices.GetService<IPresenceProof>())) { return Results.Unauthorized(); }
        loggers.CreateLogger("IntoChat.OS.Kernel.Lifecycle").LogInformation(
            "Graceful kernel shutdown requested via authenticated loopback presence proof (PID {Pid}).", Environment.ProcessId);
        lifetime.StopApplication();
        return Results.Ok(new RuntimeShutdownPayload(Stopping: true, Pid: Environment.ProcessId));
    }

    private static IResult HandlePower(
        HttpContext http,
        RuntimePowerActionRequest body,
        [FromServices] IHostApplicationLifetime lifetime,
        [FromServices] ILoggerFactory loggers)
    {
        if (!IsLoopbackRequest(http)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var action = (body.Action ?? "poweroff").Trim().ToLowerInvariant();
        if (action is not ("poweroff" or "reboot" or "reboot-update")) { return Results.BadRequest(); }
        var intent = action switch { "reboot" => "Reboot", "reboot-update" => "RebootIntoUpdatedSlot", _ => "PowerOff" };
        s_pendingPid1PowerIntent = intent;
        loggers.CreateLogger("IntoChat.OS.Kernel.Lifecycle").LogInformation(
            "Sovereign OS power transition '{Action}' ({Intent}) initiated; draining Orleans & RelateDB.", action, intent);
        lifetime.StopApplication();
        return Results.Ok(new RuntimePowerActionResponse(Accepted: true, Intent: intent));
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
    public sealed record RuntimePowerActionRequest(string? Action);
    public sealed record RuntimePowerActionResponse(bool Accepted, string Intent);
}
