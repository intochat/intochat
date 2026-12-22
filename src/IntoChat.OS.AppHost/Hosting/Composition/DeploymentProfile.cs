using Aspire.Hosting;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Microsoft.Orleans;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public sealed record DeploymentProfile
{
    public const string UiPortKey = "IntoChatOS:Http:UiPort";
    public const int DefaultUiPort = 5080;
    public const string ConfigFileKey = "IntoChatOS:ConfigFile";

    public required string Topology { get; init; }
    public bool Cloud => Topology == IntoChatOSNames.TopologyCloud;
    public bool UsesDevice => Topology is IntoChatOSNames.TopologyLocal or IntoChatOSNames.TopologyLocalCloud or IntoChatOSNames.TopologySovereign;
    public bool UsesCloud => Topology is IntoChatOSNames.TopologyCloud or IntoChatOSNames.TopologyLocalCloud;
    public required string Home { get; init; }
    public int UiPort { get; init; } = DefaultUiPort;
    public bool ShellEnabled { get; init; } = true;
    public bool FrontEnabled { get; init; } = true;
    public required IReadOnlyList<string> ModuleOverrides { get; init; }
    public required OrleansOptions Orleans { get; init; }
    private IConfiguration Configuration { get; init; } = null!;
    private IReadOnlySet<string> ExplicitlyDisabledModules { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool IsEnabled(string moduleId) => LocalRunDefaults.IsEnabled(Configuration, moduleId);

    public bool IsExplicitlyDisabled(string moduleId) => ExplicitlyDisabledModules.Contains(moduleId);

    public static DeploymentProfile From(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var configuration = builder.Configuration;
        if (configuration[ConfigFileKey] is { Length: > 0 } configFile) { configuration.AddJsonFile(configFile, optional: false); }

        var topology = ResolveTopology(configuration);
        var overrides = ExplicitModuleSettings(configuration, topology);
        var explicitlyDisabled = ExplicitDisabledModules(configuration);
        LocalRunDefaults.Apply(configuration);

        var orleans = new OrleansOptions();
        if (topology == IntoChatOSNames.TopologyCloud) { orleans.WithAzurite(); }

        return new()
        {
            Topology = topology,
            Home = IntoChatOSHome.Resolve(configuration),
            UiPort = configuration.GetValue(UiPortKey, DefaultUiPort),
            ShellEnabled = configuration.GetValue(IntoChatOSNames.ShellEnabledKey, HasLocalFlutterPackage(builder.AppHostDirectory)),
            FrontEnabled = configuration.GetValue(IntoChatOSNames.FrontEnabledKey, true),
            ModuleOverrides = overrides,
            Orleans = orleans,
            Configuration = configuration,
            ExplicitlyDisabledModules = explicitlyDisabled,
        };
    }

    private static string ResolveTopology(IConfiguration configuration)
        => IntoChatOSNames.CanonicalTopology(configuration[IntoChatOSNames.TopologyKey])
            ?? throw new InvalidOperationException($"{IntoChatOSNames.TopologyKey} must be one of {IntoChatOSNames.TopologyLocal}, {IntoChatOSNames.TopologyLocalCloud}, {IntoChatOSNames.TopologySovereign} or {IntoChatOSNames.TopologyCloud}.");

    internal static IReadOnlyList<string> ExplicitModuleSettings(IConfiguration configuration, string topology)
    {
        var defaults = LocalRunDefaults.For(topology);
        return [.. configuration.GetSection(ModuleConfiguration.ModulesSectionName).GetChildren()
            .Select(module => LocalRunDefaults.EnabledKey(module.Key))
            .Where(key => configuration[key] is { Length: > 0 } value
                && !string.Equals(value, defaults.GetValueOrDefault(key) ?? "true", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)];
    }

    private static HashSet<string> ExplicitDisabledModules(IConfiguration configuration)
    {
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in configuration.GetSection(ModuleConfiguration.ModulesSectionName).GetChildren())
        {
            if (string.Equals(configuration[LocalRunDefaults.EnabledKey(module.Key)], "false", StringComparison.OrdinalIgnoreCase))
            {
                disabled.Add(module.Key);
            }
        }

        return disabled;
    }

    private static bool HasLocalFlutterPackage(string appHostDirectory)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(appHostDirectory)); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "ui", "pubspec.yaml")))
            {
                return true;
            }
        }

        return false;
    }
}

public static class IntoChatOSHome
{
    public static string Resolve(IConfiguration configuration)
        => !string.IsNullOrWhiteSpace(configuration[IntoChatOSNames.HomeKey])
            ? Path.GetFullPath(configuration[IntoChatOSNames.HomeKey]!)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire");
}
