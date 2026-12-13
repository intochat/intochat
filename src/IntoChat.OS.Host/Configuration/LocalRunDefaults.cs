using DigitalBrain.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace IntoChat.OS.Host.Configuration;

// The module defaults of a topology: local, local+cloud, and sovereign have no external service containers, so
// IntoChatOSNames.LocalDisabledModules default to off while relate, mesh, and compute-fabric stay enabled; cloud keeps
// every module on. Every process that reads module configuration (kernel, MCP, AppHost) applies them itself, only where
// no source has set them, so an explicit IntoChatOS:Modules:<id>:Enabled from any source still wins. Legacy topology
// spellings (such as local-cloud) are never emitted here.
public static class LocalRunDefaults
{
    public static IReadOnlyDictionary<string, string?> For(string? topology)
        => IntoChatOSNames.UsesLocalModuleDefaults(topology)
            ? IntoChatOSNames.LocalDisabledModules.ToDictionary(EnabledKey, static _ => (string?)"false", StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    // Reads the topology from the configuration as composed so far; call it after every source that may set it. Appends only
    // the defaults no source has set, so later sources still win. Inserting at the front instead would make a ConfigurationManager
    // reload every source, and a one-shot stream source (the Aspire CLI hands the AppHost one) cannot be read twice.
    public static void Apply(IConfigurationBuilder configuration, IConfiguration composed)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(composed);
        var unset = For(composed[IntoChatOSNames.TopologyKey]).Where(setting => composed[setting.Key] is null);
        configuration.Add(new MemoryConfigurationSource { InitialData = unset.ToDictionary(StringComparer.OrdinalIgnoreCase) });
    }

    public static void Apply(ConfigurationManager configuration) => Apply(configuration, configuration);

    public static string EnabledKey(string moduleId) => ModuleConfiguration.ModuleSection(moduleId) + ":Enabled";

    // Whether a module runs under this configuration (defaults applied): unset means on.
    public static bool IsEnabled(IConfiguration configuration, string moduleId)
        => configuration.GetValue<bool?>(EnabledKey(moduleId)) ?? true;
}
