using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace IntoChat.Configuration;

public static class OsTopologyDefaults
{
    public static readonly IReadOnlyList<SoftwareId> LocalOptInSoftware =
    [
        new("postgres", "postgres"),
        new("artcraft", "suite"),
        new("microsoft", "playwright"),
        new("microsoft", "azure"),
    ];

    public static IReadOnlyDictionary<string, string?> DefaultsForTopology(string? topology)
        => IsDeviceTopology(topology)
            ? LocalOptInSoftware.ToDictionary(SoftwareConfiguration.EnabledKey, static _ => (string?)"false", StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    public static void ApplyTopologyDefaults(IConfigurationBuilder configuration, IConfiguration composed)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(composed);
        var unset = DefaultsForTopology(composed[$"{SoftwareConfiguration.Root}:Topology"]).Where(setting => composed[setting.Key] is null);
        _ = configuration.Add(new MemoryConfigurationSource { InitialData = unset.ToDictionary(StringComparer.OrdinalIgnoreCase) });
    }

    public static void ApplyTopologyDefaults(ConfigurationManager configuration)
        => ApplyTopologyDefaults(configuration, configuration);

    private static bool IsDeviceTopology(string? topology)
    {
        if (string.IsNullOrWhiteSpace(topology))
        {
            return true;
        }

        var trimmed = topology.Trim();
        return string.Equals(trimmed, "local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "local+cloud", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "sovereign", StringComparison.OrdinalIgnoreCase);
    }
}
