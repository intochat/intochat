using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IntoChat.OS.Host.ServiceDefaults;

public static class HealthProbes
{
    public const string HealthPath = Configuration.HostProbePaths.Health;
    public const string ReadyPath = Configuration.HostProbePaths.Ready;
    public const string AlivePath = Configuration.HostProbePaths.Alive;
    public const string DrainPath = "/drain";
    public const string LiveTag = "live";
    public const string DrainTag = "drain";
    public const string DrainDelayKey = "IntoChatOS:Http:DrainDelay";
    public static readonly TimeSpan ServerStop = TimeSpan.FromSeconds(5);

    public static bool Health(HealthCheckRegistration registration) => !Tagged(registration, DrainTag);

    public static bool Ready(HealthCheckRegistration registration) => Tagged(registration, LiveTag) || Tagged(registration, DrainTag);

    public static bool Alive(HealthCheckRegistration registration) => Tagged(registration, LiveTag);

    public static IEndpointRouteBuilder MapHealthProbes(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        _ = endpoints.MapHealthChecks(HealthPath, new HealthCheckOptions { Predicate = Health }).AllowAnonymous();
        _ = endpoints.MapHealthChecks(ReadyPath, new HealthCheckOptions { Predicate = Ready }).AllowAnonymous();
        _ = endpoints.MapHealthChecks(AlivePath, new HealthCheckOptions { Predicate = Alive }).AllowAnonymous();
        _ = endpoints.MapPost(DrainPath, static (HttpContext context, [Microsoft.AspNetCore.Mvc.FromServices] Drain drain) =>
        {
            if (!MayDrain(context.Connection.RemoteIpAddress, context.Request.Headers.ContainsKey("X-Forwarded-For"))) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
            drain.Begin();
            return Results.Accepted();
        }).AllowAnonymous();
        return endpoints;
    }

    public static bool MayDrain(IPAddress? remote, bool forwarded) => remote is not null && IPAddress.IsLoopback(remote) && !forwarded;

    private static bool Tagged(HealthCheckRegistration registration, string tag) => registration.Tags.Contains(tag);
}
