using Linear.Software.Linear.Contracts;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using Linear.Software.Linear.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Linear.Software.Linear;

[SoftwarePackage("linear", "linear", "1.0.0")]
public sealed class LinearSoftware : ISoftware<LinearOptions, LinearOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("linear", "linear");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Linear",
        Description = "Linear connector with stateful ILinearTeam and ILinearIssue neurons over SecretHeaderBinding.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(LinearSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(LinearOptions).Assembly,
        ProvidedCapabilities = ["connector.linear@1"],
        AllowedEgressSniHosts = ["api.linear.app"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.linear.api_key",
                "Linear API Key",
                AllowedSniHosts: ["api.linear.app"]),
        ],
    };

    public static void BindOptions(LinearOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<LinearGraphQlClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Header("Authorization", "connector.linear.api_key"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://api.linear.app/"));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConnectorDescriptor, LinearConnectorDescriptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, LinearSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, LinearToolContributor>());
    }
}
