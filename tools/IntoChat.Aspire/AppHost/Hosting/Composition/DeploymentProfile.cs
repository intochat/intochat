using IntoChat.Host.Configuration;
using IntoChat.Configuration;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public sealed record DeploymentProfile
{
    public const string UiPortKey = "IntoChatOS:Http:UiPort";
    public const int DefaultUiPort = 5080;
    public const string ConfigFileKey = "IntoChatOS:ConfigFile";

    public required string Topology { get; init; }
    public bool Cloud => Topology == IntoChatOSNames.TopologyCloud;
    public bool UsesDevice => Topology is IntoChatOSNames.TopologyLocal or IntoChatOSNames.TopologyLocalCloud or IntoChatOSNames.TopologySovereign;
    public bool UsesCloud => Topology is IntoChatOSNames.TopologyCloud or IntoChatOSNames.TopologyLocalCloud;
    public required SovereignHome Home { get; init; }
    public int UiPort { get; init; } = DefaultUiPort;
    public bool ShellEnabled { get; init; } = true;
    public bool FrontEnabled { get; init; } = true;
    public required IReadOnlyList<string> ModuleOverrides { get; init; }
    private IConfiguration Configuration { get; init; } = null!;
    private IReadOnlySet<string> ExplicitlyDisabledSoftware { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool IsEnabled(SoftwareId id) => SoftwareConfiguration.IsEnabled(Configuration, id);

    public bool IsEnabled(string owner, string name) => SoftwareConfiguration.IsEnabled(Configuration, owner, name);

    public bool IsExplicitlyDisabled(SoftwareId id) => ExplicitlyDisabledSoftware.Contains(id.FullName);

    public bool IsExplicitlyDisabled(string owner, string name) => ExplicitlyDisabledSoftware.Contains($"{owner}/{name}");

    public static DeploymentProfile From(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var configuration = builder.Configuration;
        if (configuration[ConfigFileKey] is { Length: > 0 } configFile) { configuration.AddJsonFile(configFile, optional: false); }

        var topology = ResolveTopology(configuration);
        var overrides = ExplicitSoftwareSettings(configuration, topology);
        var explicitlyDisabled = ExplicitDisabledSoftware(configuration);
        OsTopologyDefaults.ApplyTopologyDefaults(configuration);

        return new()
        {
            Topology = topology,
            Home = IntoChatOSHome.Resolve(configuration),
            UiPort = configuration.GetValue(UiPortKey, DefaultUiPort),
            ShellEnabled = configuration.GetValue(IntoChatOSNames.ShellEnabledKey, HasLocalShellUi(builder.AppHostDirectory)),
            FrontEnabled = configuration.GetValue(IntoChatOSNames.FrontEnabledKey, true),
            ModuleOverrides = overrides,
            Configuration = configuration,
            ExplicitlyDisabledSoftware = explicitlyDisabled,
        };
    }

    private static string ResolveTopology(IConfiguration configuration)
        => IntoChatOSNames.CanonicalTopology(configuration[IntoChatOSNames.TopologyKey])
            ?? throw new InvalidOperationException($"{IntoChatOSNames.TopologyKey} must be one of {IntoChatOSNames.TopologyLocal}, {IntoChatOSNames.TopologyLocalCloud}, {IntoChatOSNames.TopologySovereign} or {IntoChatOSNames.TopologyCloud}.");

    internal static IReadOnlyList<string> ExplicitSoftwareSettings(IConfiguration configuration, string topology)
    {
        var defaults = OsTopologyDefaults.DefaultsForTopology(topology);
        var result = new List<string>();
        foreach (var owner in configuration.GetSection(SoftwareConfiguration.SoftwareSectionName).GetChildren())
        {
            foreach (var name in owner.GetChildren())
            {
                var key = SoftwareConfiguration.EnabledKey(owner.Key, name.Key);
                if (configuration[key] is { Length: > 0 } value
                    && !string.Equals(value, defaults.GetValueOrDefault(key) ?? "true", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(key);
                }
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static HashSet<string> ExplicitDisabledSoftware(IConfiguration configuration)
    {
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var owner in configuration.GetSection(SoftwareConfiguration.SoftwareSectionName).GetChildren())
        {
            foreach (var name in owner.GetChildren())
            {
                if (string.Equals(configuration[SoftwareConfiguration.EnabledKey(owner.Key, name.Key)], "false", StringComparison.OrdinalIgnoreCase))
                {
                    disabled.Add($"{owner.Key}/{name.Key}");
                }
            }
        }

        return disabled;
    }

    private static bool HasLocalShellUi(string appHostDirectory)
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
    private const string DefaultFolderName = ".intochat-aspire";

    /// <summary>
    /// The home that <see cref="SovereignHome"/> resolves. Only when nobody asked for one does a source run get
    /// a folder of its own, so that it never opens, or resets, the home of an installed IntoChat.
    /// </summary>
    public static SovereignHome Resolve(IConfiguration configuration, Func<string, string?>? environment = null)
    {
        var home = SovereignHome.Resolve(configuration, environment: environment);
        return home.Requested is null && !home.IsInMemory
            ? home with { RootPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolderName) }
            : home;
    }
}
