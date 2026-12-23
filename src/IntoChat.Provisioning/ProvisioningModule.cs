using IntoChat.Browser;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.CiRunners;
using IntoChat.ComputeFabric;
using IntoChat.Host.Configuration;
using IntoChat.Host.Devices;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Provisioning;
using IntoChat.Limits;
using IntoChat.Modules;
using IntoChat.Modules.ArtCraft;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Google.Auth;
using IntoChat.Modules.Google.Drive;
using IntoChat.Modules.Google.Gmail;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Modules.Linear;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Microsoft.GitHub;
using IntoChat.Modules.Microsoft.Playwright;
using IntoChat.Modules.Microsoft.Windows;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Plugins;
using IntoChat.Modules.Salesforce;
using IntoChat.Modules.Web;
using IntoChat.Muncly;
using IntoChat.SystemLifecycle;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Provisioning;

[Module(ManifestName)]
public sealed partial class ProvisioningModule : IModule
{
    public const string ManifestName = "provisioning";

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(IMcpToolConnection).Assembly,
            Provides = [Capability.Storage.V1, Capability.Tools.V1],
            Needs =
            [
                Need.HttpClient("github", requestsPerMinute: 120),
                Need.Webhook("/hooks/github/{hook}", "github.repo"),
                Need.HttpClient("gmail", ModuleConfiguration.ModuleOptionsSection("gmail") + ":ApiBaseUri", requestsPerMinute: 120),
                Need.Webhook(GmailHosting.WatchPath, "gmail"),
                Need.HttpClient(LinearHosting.ManifestName, requestsPerMinute: 120),
                Need.Webhook("/hooks/linear/{hook}", LinearKeys.TeamNeuronType),
                Need.HttpClient("mcp", requestsPerMinute: 120),
                Need.HttpClient(WebHosting.ManifestName, requestsPerMinute: 60),
                Need.HttpClient(PassengerBinary.HttpClientName, requestsPerMinute: 10),
            ],
            SubModuleIds =
            [
                PluginsModule.ManifestName,
                ComputeFabricModule.ManifestName,
                CiRunnersModule.ManifestName,
                SystemLifecycleModule.ManifestName,
                BrowserModule.ManifestName,
                "host-edge",
                "windows",
                "artcraft", "cli", "github", "google-auth", "google-drive", "gmail", "linear",
                "mcp", "tools", "muncly", "playwright", "passenger", "salesforce", "webtools",
            ],
            Settings =
            [
                Setting.Of<ComputeFabricOptions>(ModuleConfiguration.ModuleOptionsSection(ComputeFabricModule.ManifestName)),
                Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
                Setting.Of<SystemLifecycleOptions>(ModuleConfiguration.ModuleOptionsSection(SystemLifecycleModule.ManifestName)),
                Setting.Of<WindowsOptions>(ModuleConfiguration.ModuleOptionsSection(WindowsHosting.ManifestName)),
                Setting.Of<ArtCraftModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ArtCraftHosting.ManifestName)),
                Setting.Of<GitHubModuleOptions>(ModuleConfiguration.ModuleOptionsSection(GitHubHosting.ManifestName)),
                Setting.Of<GoogleAuthModuleOptions>(ModuleConfiguration.ModuleOptionsSection(GoogleAuthHosting.ModuleName)),
                Setting.Of<DriveModuleOptions>(ModuleConfiguration.ModuleOptionsSection(DriveHosting.ModuleName)),
                Setting.Of<GmailModuleOptions>(ModuleConfiguration.ModuleOptionsSection("gmail")),
                Setting.Of<LinearOptions>(ModuleConfiguration.ModuleOptionsSection(LinearHosting.ManifestName)),
                Setting.Of<McpModuleOptions>(ModuleConfiguration.ModuleOptionsSection(McpHosting.ManifestName)),
                Setting.Of<MunclyOptions>(ModuleConfiguration.ModuleOptionsSection(MunclyHosting.ManifestName)),
                Setting.Of<PlaywrightModuleOptions>(ModuleConfiguration.ModuleOptionsSection(PlaywrightHosting.ManifestName)),
                Setting.Of<SalesforceModuleOptions>(ModuleConfiguration.ModuleOptionsSection("salesforce")),
                Setting.Of<WebModuleOptions>(ModuleConfiguration.ModuleOptionsSection(WebHosting.ManifestName)),
            ],
            ScopedSecrets = new Dictionary<string, IReadOnlyList<Secret>>(StringComparer.Ordinal)
            {
                [GitHubHosting.ManifestName] = [Secret.Named("private-key-pem"), Secret.Named("client-secret"), Secret.Named("webhook-secret")],
                [GoogleAuthHosting.ModuleName] = [Secret.Named("client-id"), Secret.Named("client-secret")],
                ["salesforce"] = [Secret.Named("consumer-key"), Secret.Named("consumer-secret")],
            },
            Actions = [.. GitHubHosting.Actions, .. GmailHosting.Actions, .. McpHosting.Actions, .. SalesforceHosting.Actions],
            Integrations =
            [
                GitHubHosting.Integration,
                GoogleAuthHosting.Integration,
                GmailHosting.Integration,
                LinearHosting.Integration,
                MunclyHosting.Integration,
                SalesforceHosting.Integration,
                .. WebHosting.Integrations,
            ],
            Connectors =
            [
                GitHubHosting.Connector,
                DriveHosting.Connector,
                .. GmailHosting.Connectors,
                LinearHosting.Connector,
                McpHosting.Connector,
                MunclyHosting.Connector,
                WindowsHosting.Connector,
                .. SalesforceHosting.Connectors,
                .. WebHosting.Connectors,
            ],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, WindowsConsentedFolderRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();
        services.TryAddSingleton<IntoChat.Host.Execution.IConfinedProcessRunner>(static sp =>
            IntoChat.Host.Execution.ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        services.TryAddSingleton<ISandboxProvider, TieredSandboxProvider>();
        services.TryAddSingleton<ISandboxRuntime, TieredSandboxRuntime>();
        services.TryAddSingleton<SoftwareProvisioner>();

        HostEdgeHosting.ConfigureServices(services, configuration);
        ComputeFabricModule.ConfigureServices(services, configuration);
        CiRunnersModule.ConfigureServices(services, configuration);
        SystemLifecycleModule.ConfigureServices(services, configuration);
        PluginsModule.ConfigureServices(services, configuration);
        BrowserModule.ConfigureServices(services, configuration);
        ConfigureWindowsIfEnabled(services, configuration);
    }

    private static void ConfigureWindowsIfEnabled(IServiceCollection services, IConfiguration configuration)
    {
        var enabled = (OperatingSystem.IsWindows()
            || string.Equals(configuration[LocalRunDefaults.EnabledKey(WindowsHosting.ManifestName)], "true", StringComparison.OrdinalIgnoreCase))
            && LocalRunDefaults.IsEnabled(configuration, WindowsHosting.ManifestName);
        if (!enabled)
        {
            return;
        }

        WindowsHosting.ConfigureServices(services, configuration);
        _ = services.AddModuleEndpoints(WindowsEndpoints.Map);
    }
}
