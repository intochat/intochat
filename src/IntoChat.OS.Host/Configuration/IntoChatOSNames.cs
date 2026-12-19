namespace IntoChat.OS.Host.Configuration;

public static class IntoChatOSNames
{
    public const string DefaultOwnerBrainId = "owner";
    public const string GrainStateContainer = "os-state";
    public const string GrainStateContainerKey = "IntoChatOS:Orleans:GrainStateContainer";

    public const string Storage = "storage";
    public const string Clustering = "clustering";
    public const string Reminders = "reminders";
    public const string GrainState = "grainstate";
    public const string ClusterGrainStorage = "cluster";
    public const string PlatformGrainStorage = "platform";
    public const string HomeKey = "IntoChatOS:Home";
    public const string TopologyKey = "IntoChatOS:Topology";
    public const string TopologyLocal = "local";
    public const string TopologyLocalCloud = "local+cloud";
    public const string TopologyCloud = "cloud";
    public const string TopologySovereign = "sovereign";
    public const string SocketPathKey = "IntoChatOS:SocketPath";
    public const string SocketPathEnvironmentVariable = "IntoChatOS__SocketPath";
    public const string DefaultSovereignSocketPath = "/run/intochat/neurons.sock";
    public const string BootModeKey = "IntoChatOS:Boot:Mode";
    public const string BootModeEnvironmentVariable = "IntoChatOS__Boot__Mode";
    public const string BindKey = "IntoChatOS:Bind";
    public const string CloudStorageConfigurationKey = "IntoChatOS:Cloud:Storage";
    public const string CloudKeyVaultConfigurationKey = "IntoChatOS:Cloud:KeyVault";
    public const string MasterKeyConfigurationKey = "IntoChatOS:MasterKey";
    public const string MasterKeyEnvironmentVariable = "IntoChatOS__MasterKey";
    public const string BrainStorageConfigurationKey = "IntoChatOS:Platform:Storage";
    public const string CustodyConfigurationKey = BrainStorageConfigurationKey + ":Custody";
    public const string IntegrationsSectionName = "IntoChatOS:Integrations";
    public const string ShellEnabledKey = "IntoChatOS:Shell:Enabled";
    public const string FrontEnabledKey = "IntoChatOS:Http:Front";
    public const string LocalModelKey = "IntoChatOS:Local:Model";
    public const string LocalOllamaEndpoint = "http://localhost:11434";
    public const int ContainerHttpPort = 8080;

    public static readonly IReadOnlyList<string> LocalDisabledModules =
        ["postgres", "clickhouse", "artcraft", "playwright", "azure"];

    public static string? CanonicalTopology(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) { return TopologyLocal; }
        var trimmed = value.Trim();
        foreach (var known in (string[])[TopologyLocal, TopologyLocalCloud, TopologyCloud, TopologySovereign])
        {
            if (string.Equals(trimmed, known, StringComparison.OrdinalIgnoreCase)) { return known; }
        }
        return null;
    }

    public static bool IsSovereignTopology(string? topology)
        => string.Equals(CanonicalTopology(topology), TopologySovereign, StringComparison.Ordinal);

    public static bool UsesLocalModuleDefaults(string? topology)
        => CanonicalTopology(topology) is TopologyLocal or TopologyLocalCloud or TopologySovereign;
}
