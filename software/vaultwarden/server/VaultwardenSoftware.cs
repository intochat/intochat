using Vaultwarden.Software.Server.Contracts;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Secrets;
using Vaultwarden.Software.Server.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Vaultwarden.Software.Server;

[SoftwarePackage("vaultwarden", "server", "1.0.0")]
public sealed class VaultwardenSoftware : ISoftware<VaultwardenOptions, VaultwardenOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("vaultwarden", "server");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Vaultwarden",
        Description = "Vaultwarden server external secret source implementing zero-plaintext IExternalSecretSource.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(VaultwardenSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(VaultwardenOptions).Assembly,
        ProvidedCapabilities = ["secrets.source.vaultwarden@1"],
        AllowedEgressSniHosts = ["localhost", "127.0.0.1"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.vaultwarden.access_token",
                "Vaultwarden Access Token",
                AllowedSniHosts: ["localhost", "127.0.0.1"]),
        ],
    };

    public static void BindOptions(VaultwardenOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSingleton<VaultwardenSettingsContributor>();
        services.AddSingleton<ISettingsContributor>(static sp => sp.GetRequiredService<VaultwardenSettingsContributor>());
        services.AddSingleton<IConnectorDescriptor>(static sp => sp.GetRequiredService<VaultwardenSettingsContributor>());
        services.AddSoftwareHttpClient<VaultwardenApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("connector.vaultwarden.access_token"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("http://localhost:8081/"));
    }
}
