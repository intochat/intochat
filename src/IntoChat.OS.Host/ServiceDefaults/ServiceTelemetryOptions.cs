using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.ServiceDefaults;

public sealed class ServiceTelemetryOptions
{
    public const string SectionName = "Telemetry:Tracing";
    public double? SampleRatio { get; set; }
}

public sealed class TelemetryIntegrationOptions
{
    public const string ExporterEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    [ConfigurationKeyName(ExporterEndpointKey)]
    public string? ExporterEndpoint { get; set; }

    public const string EnableSensitiveDataKey = "IntoChatOS:Modules:ai:Options:Telemetry:EnableSensitiveData";

    [ConfigurationKeyName(EnableSensitiveDataKey)]
    public bool? EnableSensitiveData { get; set; }

    public static TelemetryIntegrationOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new TelemetryIntegrationOptions
        {
            ExporterEndpoint = configuration[ExporterEndpointKey],
            EnableSensitiveData = configuration.GetValue<bool?>(EnableSensitiveDataKey),
        };
    }
}
