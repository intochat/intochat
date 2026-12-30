using IntoChat.Host.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace IntoChat.Runtime.Hosting;

public static class RuntimeHostDefaults
{
    public static TBuilder AddRuntimeDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        IntoChatOSHostConventions.EnsureRegistered();
        builder.Logging.AddOpenTelemetry(static o => { o.IncludeFormattedMessage = true; o.IncludeScopes = true; });

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(
                builder.Configuration["OTEL_SERVICE_NAME"] ?? builder.Environment.ApplicationName,
                serviceNamespace: "IntoChat"))
            .WithMetrics(static m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("IntoChat", "IntoChat.*", "Microsoft.Extensions.AI", "Microsoft.Orleans", IntoChat.Sdk.Identity.AuthorityShadow.MeterName))
            .WithTracing(t => t
                .AddAspNetCoreInstrumentation(static o => o.Filter = static ctx =>
                    !ctx.Request.Path.StartsWithSegments(HostProbePaths.Health, StringComparison.OrdinalIgnoreCase)
                    && !ctx.Request.Path.StartsWithSegments(HostProbePaths.Ready, StringComparison.OrdinalIgnoreCase)
                    && !ctx.Request.Path.StartsWithSegments(HostProbePaths.Alive, StringComparison.OrdinalIgnoreCase))
                .AddHttpClientInstrumentation()
                .AddSource(builder.Environment.ApplicationName, "IntoChat", "IntoChat.*", "Microsoft.Extensions.AI", "Microsoft.Orleans.Application", "Npgsql", "Experimental.ModelContextProtocol"));

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        builder.Services.AddSingleton<RuntimeDrainState>();
        builder.Services.AddHealthChecks()
            .AddCheck("self", static () => HealthCheckResult.Healthy(), ["live"])
            .AddCheck<DrainReadinessCheck>("drain", tags: ["ready"]);
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(static h => h.AddServiceDiscovery());
        return builder;
    }

    public static WebApplication MapRuntimeProbes(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapHealthChecks(HostProbePaths.Health).AllowAnonymous();
        app.MapHealthChecks(HostProbePaths.Ready).AllowAnonymous();
        app.MapHealthChecks(HostProbePaths.Alive, new HealthCheckOptions { Predicate = static r => r.Tags.Contains("live") }).AllowAnonymous();
        app.MapPost("/drain", static (HttpContext http, [Microsoft.AspNetCore.Mvc.FromServices] RuntimeDrainState drain) =>
        {
            if (!IntoChat.Kernel.RuntimeShutdownEndpoints.IsLoopbackRequest(http))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var proof = http.RequestServices.GetService<IntoChat.Sdk.Identity.IPresenceProof>();
            if (!IntoChat.Kernel.RuntimeShutdownEndpoints.HasValidPresenceProof(http.Request, proof))
            {
                return Results.Unauthorized();
            }

            drain.MarkDraining();
            return Results.Accepted();
        }).AllowAnonymous().ExcludeFromDescription();
        return app;
    }
}

internal sealed class RuntimeDrainState
{
    private volatile bool _draining;
    public bool IsDraining => _draining;
    public void MarkDraining() => _draining = true;
}

internal sealed class DrainReadinessCheck(RuntimeDrainState drain) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(drain.IsDraining
            ? HealthCheckResult.Unhealthy("Runtime instance is draining.")
            : HealthCheckResult.Healthy());
}
