using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.LocalSetup;

// The only file in this library that spells configuration keys; everything else speaks through these members.
public static class LocalSetupKeys
{
    public const string Topology = IntoChatOSNames.TopologyKey;
    public const string ConfigFile = "IntoChatOS:ConfigFile";
    public const string ShellEnabled = IntoChatOSNames.ShellEnabledKey;
    public const string ModelOverride = IntoChatOSNames.LocalModelKey;
    public const string LocalOllamaEndpoint = IntoChatOSNames.LocalOllamaEndpoint;
    public const string LocalTopology = IntoChatOSNames.TopologyLocal;
    public const string SovereignTopology = IntoChatOSNames.TopologySovereign;
    public const string SocketPath = IntoChatOSNames.SocketPathKey;
    public const string SocketPathEnvironmentVariable = IntoChatOSNames.SocketPathEnvironmentVariable;
    public const string BootMode = IntoChatOSNames.BootModeKey;
    public const string BootModeEnvironmentVariable = IntoChatOSNames.BootModeEnvironmentVariable;
    // Mirrors the AppHost's DeploymentProfile.UiPortKey and DefaultUiPort; preflight reads the port before AppHost composition.
    public const string UiPortKey = "IntoChatOS:Http:UiPort";
    public const int DefaultUiPort = 5080;

    public static string Argument(string key, string value) => $"--{key}={value}";
}
