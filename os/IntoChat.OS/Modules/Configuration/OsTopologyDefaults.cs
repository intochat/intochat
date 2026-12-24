using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace IntoChat.Modules.Configuration;

public static class OsTopologyDefaults
{
    public static readonly IReadOnlyList<string> LocalOptInSoftware =
        ["postgres", "artcraft", "playwright", "azure"];

    public static IReadOnlyDictionary<string, string?> DefaultsForTopology(string? topology)
        => IsDeviceTopology(topology)
            ? LocalOptInSoftware.ToDictionary(ModuleConfiguration.EnabledKey, static _ => (string?)"false", StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    public static void ApplyTopologyDefaults(IConfigurationBuilder configuration, IConfiguration composed)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(composed);
        var unset = DefaultsForTopology(composed[$"{ModuleConfiguration.Root}:Topology"]).Where(setting => composed[setting.Key] is null);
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
