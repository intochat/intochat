using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;
using IntoChat.OS.Modules.Linear.Webhook;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Linear;

[Module(ManifestName)]
public sealed class LinearModule : Module
{
    public const string ManifestName = "linear";
    public const string ClientIdField = "ClientId";
    public const string ClientSecretField = "ClientSecret";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs:
        [
            Need.HttpClient(ManifestName, requestsPerMinute: 120),
            Need.Webhook("/hooks/linear/{hook}", LinearKeys.TeamNeuronType),
        ],
        Settings: [Setting.Of<LinearOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: [])
    {
        Auth = new ModuleAuth(ManifestName, []),
    };

    public static System.Reflection.Assembly? Contracts => typeof(ILinearTeam).Assembly;

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(ManifestName, "Linear")
        .OffersSetting(ClientIdField)
        .OffersSecret(ClientSecretField);

    public static ConnectorDefinition Connector => new(ManifestName, "Linear", ["oauth", "api-key"], [])
    {
        OptionalIntegrations = [ManifestName],
        Neurons = [typeof(ILinearTeam), typeof(ILinearProject), typeof(ILinearIssue)],
        Signals =
        [
            typeof(Signals.LinearIssueCreated),
            typeof(Signals.LinearIssueTransitioned),
            typeof(Signals.LinearIssueUpdated),
            typeof(Signals.LinearCommentAdded),
        ],
        OAuthMethods =
        [
            new("oauth", "https://linear.app/oauth/authorize", "https://api.linear.app/oauth/token",
                ["read", "write", "issues:create", "comments:create", "admin"], ManifestName, ClientIdField, ClientSecretField)
            {
                AuthorizationParameters = new(StringComparer.Ordinal) { ["actor"] = "app", ["prompt"] = "consent" },
                PublicClient = true,
            },
        ],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<LinearApi>();
        services.AddOsWebhooks(configuration);
        services.AddSingleton<IWebhookReceiver, LinearHookReceiver>();
        services.AddLinearHooks();
        services.AddOsEgressHost(configuration);
        services.AddConnectorHttpClient(LinearApi.HttpClientName, EgressPolicy.FixedHosts(LinearApi.Host), timeout: TimeSpan.FromSeconds(30), maxResponseBytes: 2_097_152);
    }
}
