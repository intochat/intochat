using GitHub.Software.GitHub.Contracts;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using GitHub.Software.GitHub.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GitHub.Software.GitHub;

[SoftwarePackage("github", "github", "1.0.0")]
public sealed class GitHubSoftware : ISoftware<GitHubOptions, GitHubOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("github", "github");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "GitHub",
        Description = "GitHub connector with stateful IGitHubRepo, IGitHubPullRequest, and IGitHubIssue neurons emitting reactive DGI signals.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GitHubSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(GitHubOptions).Assembly,
        ProvidedCapabilities = ["connector.github@1"],
        AllowedEgressSniHosts = ["api.github.com", "api.githubcopilot.com"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.github.token",
                "GitHub Personal Access / OAuth Token",
                AllowedSniHosts: ["api.github.com", "api.githubcopilot.com"]),
        ],
    };

    public static void BindOptions(GitHubOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<GitHubApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("connector.github.token"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c =>
            {
                c.BaseAddress = new Uri("https://api.github.com/");
                c.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-GitHub/1.0");
            });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConnectorDescriptor, GitHubConnectorDescriptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, GitHubSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, GitHubToolContributor>());
    }
}
