using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Sdk.Connectors.Connections;

public static class HostConfiguration
{
    public const string OtlpEndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public static string? Parameter(this IConfiguration configuration, string name) =>
        configuration.FirstNonWhiteSpace($"Parameters:{name}", name);

    public static string? IntegrationValue(this IConfiguration configuration, string integrationId, string field) =>
        configuration.FirstNonWhiteSpace(IntegrationSchema.Key(integrationId, field));

    public static string? IntegrationValue(this IConfiguration configuration, IntegrationSchema schema, string field)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return configuration.FirstNonWhiteSpace(schema.Key(field));
    }

    public static string? OtlpEndpoint(this IConfiguration configuration) =>
        configuration.FirstNonWhiteSpace(OtlpEndpointVariable);

    public static string? ConnectionString(this IConfiguration configuration, string name) =>
        FirstNonWhiteSpace(configuration.GetConnectionString(name));

    public static string? HostKey(this IConfiguration configuration, string key, string? legacyKey = null) =>
        legacyKey is null
            ? configuration.FirstNonWhiteSpace(key)
            : configuration.FirstNonWhiteSpace(key, legacyKey);

    public static string? Variable(this IConfiguration configuration, string name) =>
        configuration.FirstNonWhiteSpace(name);

    public static bool IsSoftwareOptionSet(this IConfiguration configuration, SoftwareId softwareId, string optionName) =>
        configuration.FirstNonWhiteSpace($"{SoftwareConfiguration.Section(softwareId)}:{optionName}") is not null;

    private static string? FirstNonWhiteSpace(this IConfiguration configuration, params string[] keys)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        foreach (var key in keys)
        {
            if (FirstNonWhiteSpace(configuration[key]) is { } value)
            {
                return value;
            }
        }
        return null;
    }

    private static string? FirstNonWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
