using IntoChat.Muncly;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Limits;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Cli;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Google.Auth;
using IntoChat.OS.Modules.Google.Drive;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Passenger;
using IntoChat.OS.Modules.Salesforce;
using IntoChat.OS.Modules.Tools;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Plugins;

[Module(ManifestName)]
public sealed partial class PluginsModule : IModule
{
    public const string ManifestName = "plugins";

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
            SubModuleIds = ["artcraft", "cli", "github", "google-auth", "google-drive", "gmail", "linear", "mcp", "tools", "muncly", "playwright", "passenger", "salesforce", "webtools"],
            Settings =
            [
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
                .. SalesforceHosting.Connectors,
                .. WebHosting.Connectors,
            ],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (LocalRunDefaults.IsEnabled(configuration, ArtCraftHosting.ManifestName)) { ArtCraftHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, CliHosting.ManifestName)) { CliHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, GitHubHosting.ManifestName)) { GitHubHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, GoogleAuthHosting.ModuleName)) { GoogleAuthHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, DriveHosting.ModuleName)) { DriveHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, "gmail")) { GmailHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, LinearHosting.ManifestName)) { LinearHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, McpHosting.ManifestName)) { McpHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, "tools")) { ToolsHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, MunclyHosting.ManifestName)) { MunclyHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, PlaywrightHosting.ManifestName)) { PlaywrightHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, PassengerHosting.ManifestName)) { PassengerHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, "salesforce")) { SalesforceHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, WebHosting.ManifestName)) { WebHosting.ConfigureServices(services, configuration); }

        _ = services.AddModuleEndpoints(endpoints =>
        {
            if (LocalRunDefaults.IsEnabled(configuration, "gmail"))
            {
                GmailWebhook.Map(endpoints);
            }
        });
    }
}
