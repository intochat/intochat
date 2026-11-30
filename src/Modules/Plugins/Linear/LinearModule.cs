using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Linear.Webhook;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Linear;

// Linear workspaces as connections ({brain}/connection/linear/{id}), their remote MCP tools (connection/mcp/linear), the
// organization webhook each creates for its own hook (POST /hooks/linear/{hook}), and the Linear app with its page under
// Settings > Apps.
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
            Need.Webhook("/hooks/linear/{hook}", "linear.workspace"),
        ],
        Settings: [Setting.Of<LinearOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        // The OAuth client secret is the linear Integration's optional field, not a module secret: a kernel without it still runs
        // (a desktop signs in through IntoChat Cloud, or as a public PKCE client). Each webhook's secret is its connection's own.
        Secrets: [])
    {
        Auth = new ModuleAuth(ManifestName, []),
    };

    public static System.Reflection.Assembly? Contracts => typeof(ILinearWorkspace).Assembly;

    // The OAuth app's ClientId is public; a desktop holds only it and signs in as a public PKCE client. The secret lives where
    // the app is operated (IntoChat Cloud).
    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(ManifestName, "Linear")
        .OffersSetting(ClientIdField)
        .OffersSecret(ClientSecretField);

    // actor=app makes the token act as the IntoChat app, so comments and issues Ino writes show the app, not the person.
    // "admin" lets the workspace create its own organization webhook for live events (the owner's choice); a person who declines
    // it or is not a workspace admin still connects, and the connection catches up without live events.
    public static ConnectorDefinition Connector => new(ManifestName, "Linear", ["oauth", "api-key"], [])
    {
        OptionalIntegrations = [ManifestName],
        Neurons = [typeof(ILinearWorkspace)],
        Signals = [typeof(Signals.LinearIssueChanged), typeof(Signals.LinearCommentAdded)],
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
        services.TryAddSingleton<ILinearApi, LinearApi>();
        services.AddOsWebhooks(configuration);
        services.AddSingleton<IWebhookReceiver, LinearHookReceiver>();
        services.AddHostedService<LinearHooks>();
        // Every connection is vetted at connect time (no private, loopback or link-local address), never redirected or proxied.
        services.AddHttpClient(LinearApi.HttpClientName, static client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ConnectCallback = new DigitalBrain.Capabilities.Http.VettedConnect(DigitalBrain.Capabilities.Http.VettedConnect.Dns).Connect,
            });
        if (!services.Any(static d => d.ImplementationInstance is CompiledAppsRegistration registration && registration.Assembly == typeof(LinearModule).Assembly))
        {
            services.AddSingleton(new CompiledAppsRegistration(typeof(LinearModule).Assembly));
        }
    }
}
