using DigitalBrain.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace IntoChat.OS.Host.Configuration;

public static class LocalRunDefaults
{
    static LocalRunDefaults() => Modules.OsModule.InitializeConfigurationRoot();

    public static IReadOnlyDictionary<string, string?> For(string? topology)
        => IntoChatOSNames.UsesLocalModuleDefaults(topology)
            ? IntoChatOSNames.LocalDisabledModules.ToDictionary(EnabledKey, static _ => (string?)"false", StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    public static void Apply(IConfigurationBuilder configuration, IConfiguration composed)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(composed);
        var unset = For(composed[IntoChatOSNames.TopologyKey]).Where(setting => composed[setting.Key] is null);
        _ = configuration.Add(new MemoryConfigurationSource { InitialData = unset.ToDictionary(StringComparer.OrdinalIgnoreCase) });
    }

    public static void Apply(ConfigurationManager configuration) => Apply(configuration, configuration);

    public static string EnabledKey(string moduleId) => ModuleConfiguration.ModuleSection(moduleId) + ":Enabled";

    public static bool IsEnabled(IConfiguration configuration, string moduleId)
        => configuration.GetValue<bool?>(EnabledKey(moduleId)) ?? true;
}
