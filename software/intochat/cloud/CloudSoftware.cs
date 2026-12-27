using IntoChat.Software.Cloud.Contracts;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Software.Cloud.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Cloud;

[SoftwarePackage("intochat", "cloud", "1.0.0")]
public sealed class CloudSoftware : ISoftware<CloudOptions, CloudOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "cloud");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Cloud",
        Description = "IntoChat Cloud Drive (storage://cloud/ IStorage) and multi-service OAuth/webhook integration broker.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(CloudSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(CloudOptions).Assembly,
        ProvidedCapabilities = ["storage@1", "cloud.broker@1"],
        AllowedEgressSniHosts = ["cloud.intochat.ai", "api.intochat.ai"],
        Secrets =
        [
            new SecretDeclaration(
                "cloud.device_token",
                "IntoChat Cloud Device Link Token",
                AllowedSniHosts: ["cloud.intochat.ai", "api.intochat.ai"]),
        ],
    };

    public static void BindOptions(CloudOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<CloudStorageHttpClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.DeviceLink("cloud.device_token"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://cloud.intochat.ai/"));
        services.AddSingleton<CloudDriveSettingsContributor>();
        services.AddSingleton<IntoChat.Sdk.Settings.ISettingsContributor>(static sp => sp.GetRequiredService<CloudDriveSettingsContributor>());
        services.AddSingleton<IntoChat.Sdk.Connectors.IConnectorDescriptor>(static sp => sp.GetRequiredService<CloudDriveSettingsContributor>());
    }
}
