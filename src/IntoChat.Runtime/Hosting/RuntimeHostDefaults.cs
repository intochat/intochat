using IntoChat.Host.Configuration;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Logs;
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
                .AddMeter("IntoChat", "IntoChat.*", "Microsoft.Extensions.AI", "Microsoft.Orleans", IntoChat.Access.AuthorityShadow.MeterName))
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

        builder.Services.AddHealthChecks().AddCheck("self", static () => HealthCheckResult.Healthy(), ["live"]);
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
        return app;
    }
}
