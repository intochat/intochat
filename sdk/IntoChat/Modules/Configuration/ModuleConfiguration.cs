using System.Text.Json;
using IntoChat.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.Configuration;

public static class ModuleConfiguration
{
    public const string Root = "IntoChatOS";

    public static string ModulesSectionName => $"{Root}:Modules";

    public static string WorkshopSectionName => $"{Root}:Workshop";

    public static string IntegrationsSectionName => $"{Root}:Integrations";

    public static string ModuleSection(ModuleId moduleId) => $"{ModulesSectionName}:{moduleId}";

    public static string ModuleSection(string moduleId) => ModuleSection(new ModuleId(moduleId));

    public static string EnabledKey(string softwareOrModuleId) => ModuleSection(softwareOrModuleId) + ":Enabled";

    public static bool IsEnabled(IConfiguration configuration, string softwareOrModuleId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue<bool?>(EnabledKey(softwareOrModuleId)) ?? true;
    }

    public static string ModuleOptionsSection(ModuleId moduleId) => ModuleSection(moduleId) + ":Options";

    public static string ModuleOptionsSection(string moduleId) => ModuleOptionsSection(new ModuleId(moduleId));

    public static string CompositionModuleOptionsSection(string compositionName, ModuleId moduleId)
        => $"{Root}:Compositions:{compositionName}:Modules:{moduleId}:Options";

    public static string CompositionModuleOptionsSection(string compositionName, string moduleId)
        => CompositionModuleOptionsSection(compositionName, new ModuleId(moduleId));

    public static string ConnectionsSectionName => $"{Root}:Connections";

    public static string ConnectionsPublicOriginKey => ConnectionsSectionName + ":PublicOrigin";

    public static string DiagnosticsKey => $"{Root}:Diagnostics:Key";

    public static string ConnectionsTokenEndpointKey(string connectorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectorId);
        return $"{ConnectionsSectionName}:TokenEndpoints:{connectorId}";
    }

    public static string EnvironmentName(string configurationKey) => ConfigurationKeyGrammar.EnvironmentName(configurationKey);

    public static string ConfigurationName(string environmentName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        return environmentName.Replace("__", ":", StringComparison.Ordinal);
    }

    public static string EnvironmentName(string configurationRoot, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return EnvironmentName($"{configurationRoot}:{name}");
    }

    public static string IntegrationEnvironmentName(string integrationId, string field)
        => EnvironmentName(ConfigurationKeyGrammar.IntegrationKey(integrationId, field));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Module option classes and their public parameterless constructors are preserved by AotPreservationGenerator.")]
    public static Dictionary<string, string?> Flatten(object options, string section, bool omitDefaults = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        var declared = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Collect(IntoChat.Invocation.RuntimeProtocol.SerializeToElement(options, options.GetType()), section, declared);
        if (!omitDefaults) { return declared; }
        var defaults = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var defaultObj = Activator.CreateInstance(options.GetType())!;
        Collect(IntoChat.Invocation.RuntimeProtocol.SerializeToElement(defaultObj, defaultObj.GetType()), section, defaults);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in declared)
        {
            if (!defaults.TryGetValue(pair.Key, out var fallback) || fallback != pair.Value) { values[pair.Key] = pair.Value; }
        }
        return values;

        static void Collect(JsonElement element, string path, Dictionary<string, string?> into)
        {
            if (element.ValueKind == JsonValueKind.Object)
            { foreach (var property in element.EnumerateObject()) { Collect(property.Value, path + ":" + property.Name, into); } }
            else if (element.ValueKind == JsonValueKind.Array)
            { var index = 0; foreach (var value in element.EnumerateArray()) { Collect(value, path + ":" + index++, into); } }
            else { into[path] = element.ValueKind == JsonValueKind.Null ? null : element.ToString(); }
        }
    }
}
