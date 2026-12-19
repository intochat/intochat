using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Infrastructure.Contracts.Http;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class GitHubModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "github";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs:
        [
            Need.HttpClient("github", requestsPerMinute: 120),
            Need.Webhook("/hooks/github/{hook}", "github.repo"),
        ],
        Settings: [Setting.Of<GitHubModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: [Secret.Named("private-key-pem"), Secret.Named("client-secret"), Secret.Named("webhook-secret")])
    {
        Auth = new ModuleAuth("github", []),
        Actions =
        [
            new("github.branch.push", "push a GitHub branch", null),
            new("github.pull-request.create", "create a GitHub pull request", null),
            new("github.pull-request.ready", "mark a GitHub pull request ready for review", null),
            new("github.pull-request.close", "close a GitHub pull request", null),
            new("github.pull-request.merge", "merge a GitHub pull request", null),
            new("github.review.reply", "reply to a GitHub review comment", null),
            new("github.review.submit", "submit a GitHub pull request review", null),
            new("github.issue.create", "create a GitHub issue", null),
            new("github.issue.comment", "comment on a GitHub issue or pull request", null),
            new("github.issue.edit", "edit a GitHub issue", null),
            new("github.issue.label", "add or remove labels on a GitHub issue", null),
            new("github.issue.assign", "assign a GitHub issue", null),
            new("github.issue.close", "close a GitHub issue", null),
            new("github.issue.reopen", "reopen a GitHub issue", null),
        ],
    };

    public static System.Reflection.Assembly? Contracts => typeof(IGitHubRepo).Assembly;

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("github", "GitHub")
        .RequiresSecret("PrivateKeyPem")
        .RequiresSetting("AppId")
        .OffersSetting("ClientId")
        .OffersSecret("ClientSecret")
        .OffersSecret("WebhookSecret");

    public static ConnectorDefinition Connector => new("github", "GitHub", ["oauth", "device", "pat"], [])
    {
        OptionalIntegrations = ["github"],
        Neurons = [typeof(IGitHubRepo), typeof(IGitHubIssue), typeof(IGitHubPullRequest)],
        Signals =
        [
            typeof(GitHubIssueOpened),
            typeof(GitHubIssueEdited),
            typeof(GitHubIssueCommented),
            typeof(GitHubIssueLabeled),
            typeof(GitHubIssueClosed),
            typeof(GitHubPrOpened),
            typeof(GitHubPrSynchronized),
            typeof(GitHubPrReviewed),
            typeof(GitHubPrChecksChanged),
            typeof(GitHubPrMerged),
            typeof(GitHubPrReadyForReview),
            typeof(GitHubPrClosed),
        ],
        OAuthMethods = [new("oauth", "https://github.com/login/oauth/authorize", "https://github.com/login/oauth/access_token", [], "github", "ClientId", "ClientSecret")],
        DeviceMethods = [new("device", "https://github.com/login/device/code", "https://github.com/login/oauth/access_token", [], IntegrationId: "github", ClientIdField: "ClientId", DisplayName: "GitHub Device Login")],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton<GitHubAppRegistration>();
        services.AddSingleton<GitHubInstallationTokens>();
        services.AddSingleton<IGitHubInstallationVerifier>(static sp => sp.GetRequiredService<GitHubInstallationTokens>());
        services.TryAddSingleton<IGitHubRepositorySource, GitHubRepositorySource>();
        services.AddSingleton<IGitHubUserAccess, GitHubUserAccess>();
        services.AddSingleton<GitHubTokenRefresher>();
        services.AddOsWebhooks(configuration);
        services.AddSingleton<IWebhookReceiver, GitHubHookReceiver>();
        services.TryAddSingleton<IGitHubHookApi, GitHubHookApi>();
        services.AddOsEgressHost(configuration);
        ConfigureHttpClients(services);
        services.AddHostedService<GitHubHooks>();
        services.TryAddSingleton<IWorkTree, WorkTreeService>();
    }

    private static void ConfigureHttpClients(IServiceCollection services)
    {
        services.AddEgressClient(GitHubRepositorySource.HttpClientName, EgressPolicy.FixedHosts("api.github.com"))
            .ConfigureHttpClient(static client => { client.Timeout = TimeSpan.FromSeconds(20); client.MaxResponseContentBufferSize = 2_097_152; })
            .AddHttpMessageHandler(static () => new BoundedResponseDelegatingHandler(maxBytes: 2_097_152));
        services.AddEgressClient(GitHubHookApi.HttpClientName, EgressPolicy.FixedHosts("api.github.com"))
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddEgressClient(GitHubInstallationTokens.HttpClientName, EgressPolicy.FixedHosts("api.github.com"))
            .ConfigureHttpClient(static client => { client.Timeout = TimeSpan.FromSeconds(20); client.MaxResponseContentBufferSize = 65536; })
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(15) });
        services.AddEgressClient(GitHubUserAccess.HttpClientName, EgressPolicy.FixedHosts("api.github.com"))
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false });
    }
}
