using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace IntoChat.OS.Host.ServiceDefaults;

public static class ServiceDefaultsExtensions
{
    private const string ServiceNamespace = "IntoChat.OS";
    public const string ProductTelemetryPrefix = "IntoChat";
    private const string AzuriteAccountPathSegment = "/devstoreaccount1/";
    private const string ReportKindTag = "intochatos.runtime.report";
    private const string HeartbeatReport = "heartbeat";

    private static readonly HashSet<string> KeepaliveSpanNames = new(StringComparer.Ordinal)
    {
        "IBrainRuntimeEdge/Heartbeat",
        "IBrainRuntimeEdge/Authorize",
        "INeuron/Watch",
        "INeuron/Unwatch",
    };

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        Configuration.IntoChatOSHostConventions.EnsureRegistered();
        OpenPostureLoopback.Validate(builder.Configuration);
        BindPolicyKestrel.Validate(builder.Configuration);
        _ = builder.Services.AddOpenPostureBackstop();
        _ = builder.Logging.AddFilter(typeof(OpenPostureLoopback).FullName, LogLevel.Information);

        ConfigureOpenTelemetry(builder);
        AddDefaultHealthChecks(builder);
        _ = builder.Services.AddServiceDiscovery();
        _ = builder.Services.ConfigureHttpClientDefaults(static http => http.AddServiceDiscovery());

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapHealthProbes();
        _ = app.MapTelemetryExportBarrier();
        return app;
    }

    private static void AddDefaultHealthChecks<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        _ = builder.Services.AddSingleton<Drain>();
        _ = builder.Services.AddHostedService(static services => services.GetRequiredService<Drain>());
        _ = builder.Services
            .AddHealthChecks()
            .AddCheck("self", static () => HealthCheckResult.Healthy(), [HealthProbes.LiveTag])
            .AddCheck<Drain>(HealthProbes.DrainTag, tags: [HealthProbes.DrainTag]);
    }

    private static void ConfigureOpenTelemetry<TBuilder>(TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        var options = builder.Configuration.GetSection(ServiceTelemetryOptions.SectionName).Get<ServiceTelemetryOptions>() ?? new();
        var integration = builder.Configuration.Get<TelemetryIntegrationOptions>() ?? new();
        var sampleRatio = Math.Clamp(options.SampleRatio ?? 1d, 0d, 1d);
        var sampler = new SuppressNoiseSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(sampleRatio)));

        ConfigureTelemetryLogging(builder, integration);
        _ = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => ConfigureServiceResource(builder, resource))
            .WithMetrics(ConfigureMetrics)
            .WithTracing(tracing => ConfigureTracing(builder, tracing, sampler));

        if (!string.IsNullOrWhiteSpace(integration.ExporterEndpoint))
        {
            _ = builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }
    }

    private static void ConfigureTelemetryLogging<TBuilder>(TBuilder builder, TelemetryIntegrationOptions integration)
        where TBuilder : IHostApplicationBuilder
    {
        _ = builder.Logging.AddOpenTelemetry(static logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });
        _ = builder.Logging.SetMinimumLevel(LogLevel.Warning);
        if (integration.EnableSensitiveData == true)
        {
            _ = builder.Logging.AddFilter("Microsoft.Extensions.AI.OpenTelemetryChatClient", LogLevel.Information);
        }
    }

    private static void ConfigureServiceResource<TBuilder>(TBuilder builder, ResourceBuilder resource)
        where TBuilder : IHostApplicationBuilder
    {
        if (builder.Configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } configured && !string.IsNullOrWhiteSpace(configured))
        {
            _ = resource.AddService(serviceName: configured, serviceNamespace: ServiceNamespace, autoGenerateServiceInstanceId: false);
            return;
        }

        _ = resource.AddService(serviceName: builder.Environment.ApplicationName, serviceNamespace: ServiceNamespace);
    }

    private static void ConfigureMetrics(MeterProviderBuilder metrics)
        => _ = metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddMeter(ProductTelemetryPrefix)
            .AddMeter($"{ProductTelemetryPrefix}.*")
            .AddMeter("Experimental.Microsoft.Extensions.AI")
            .AddMeter("Experimental.Microsoft.Extensions.AI.*")
            .AddMeter("Microsoft.Extensions.AI")
            .AddMeter("Microsoft.Extensions.AI.*")
            .AddMeter("Microsoft.Orleans")
            .AddMeter(DigitalBrain.Access.AuthorityShadow.MeterName);

    private static void ConfigureTracing<TBuilder>(TBuilder builder, TracerProviderBuilder tracing, Sampler sampler)
        where TBuilder : IHostApplicationBuilder
        => _ = tracing
            .SetSampler(sampler)
            .AddProcessor(new SuppressNoiseActivityProcessor())
            .AddSource(builder.Environment.ApplicationName)
            .AddSource(ProductTelemetryPrefix)
            .AddSource($"{ProductTelemetryPrefix}.*")
            .AddSource("DigitalBrain.Signals")
            .AddSource("Experimental.Microsoft.Extensions.AI")
            .AddSource("Experimental.Microsoft.Extensions.AI.*")
            .AddSource("Microsoft.Extensions.AI")
            .AddSource("Microsoft.Extensions.AI.*")
            .AddSource("Microsoft.Orleans.Application")
            .AddSource("ClickHouse.Driver")
            .AddSource("Npgsql")
            .AddSource("IntoChat.RelateDb")
            .AddSource("IntoChat.Memory")
            .AddSource("IntoChat.Qdrant")
            .AddSource("Experimental.ModelContextProtocol")
            .AddAspNetCoreInstrumentation(static options => options.Filter = ShouldRecordAspNetCoreRequest)
            .AddHttpClientInstrumentation(static options => options.FilterHttpRequestMessage = ShouldRecordHttpRequest);

    private static bool ShouldRecordAspNetCoreRequest(Microsoft.AspNetCore.Http.HttpContext context)
        => !context.Request.Path.Equals(TelemetryExportBarrier.Path, StringComparison.OrdinalIgnoreCase)
            && !context.Request.Path.StartsWithSegments(HealthProbes.HealthPath, StringComparison.OrdinalIgnoreCase)
            && !context.Request.Path.StartsWithSegments(HealthProbes.AlivePath, StringComparison.OrdinalIgnoreCase)
            && !context.Request.Path.StartsWithSegments(HealthProbes.ReadyPath, StringComparison.OrdinalIgnoreCase);

    private static bool ShouldRecordHttpRequest(HttpRequestMessage request)
        => !IsAzuriteRequest(request)
            && !string.Equals(request.RequestUri?.AbsolutePath, TelemetryExportBarrier.Path, StringComparison.OrdinalIgnoreCase);

    private static bool IsAzuriteRequest(HttpRequestMessage request)
        => request.RequestUri?.AbsolutePath is { } path
            && path.Contains(AzuriteAccountPathSegment, StringComparison.OrdinalIgnoreCase);

    private static bool IsAzureStorageNoiseName(string name)
        => name.StartsWith("TableClient.", StringComparison.Ordinal)
            || name.StartsWith("TableServiceClient.", StringComparison.Ordinal)
            || name.StartsWith("BlobClient.", StringComparison.Ordinal)
            || name.StartsWith("BlobBaseClient.", StringComparison.Ordinal)
            || name.StartsWith("BlobContainerClient.", StringComparison.Ordinal)
            || name.StartsWith("BlobServiceClient.", StringComparison.Ordinal)
            || name.StartsWith("QueueClient.", StringComparison.Ordinal)
            || name.StartsWith("QueueServiceClient.", StringComparison.Ordinal);

    private static bool IsAzureStorageNoiseSource(string sourceName)
        => sourceName.StartsWith("Azure.Data.Tables", StringComparison.Ordinal)
            || sourceName.StartsWith("Azure.Storage", StringComparison.Ordinal)
            || string.Equals(sourceName, "Azure.Core.Http", StringComparison.Ordinal);

    private static bool IsAzureStorageNamespace(string? azNamespace)
        => azNamespace is "Microsoft.Tables" or "Microsoft.Storage" or "Microsoft.Blobs" or "Microsoft.Queue";

    private static bool IsAzureStorageNoise(Activity activity)
        => IsAzureStorageNoiseName(activity.OperationName)
            || IsAzureStorageNoiseSource(activity.Source.Name)
            || (activity.GetTagItem("az.namespace") is string azNamespace && IsAzureStorageNamespace(azNamespace));

    private static bool IsSuccessfulKeepaliveReport(Activity activity)
        => activity.Kind is ActivityKind.Server or ActivityKind.Client
            && activity.Status != ActivityStatusCode.Error
            && activity.GetTagItem("http.response.status_code") is int status and < 400
            && activity.GetTagItem(ReportKindTag) is HeartbeatReport;

    private sealed class SuppressNoiseSampler(Sampler inner) : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
            => IsAzureStorageNoiseName(samplingParameters.Name) || KeepaliveSpanNames.Contains(samplingParameters.Name)
                ? new SamplingResult(SamplingDecision.Drop)
                : inner.ShouldSample(in samplingParameters);
    }

    private sealed class SuppressNoiseActivityProcessor : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            if (!IsAzureStorageNoise(activity) && !IsSuccessfulKeepaliveReport(activity))
            {
                return;
            }

            activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            activity.IsAllDataRequested = false;
        }
    }
}
