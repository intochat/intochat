using OnePassword.Software.Connect.Contracts;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using OnePassword.Software.Connect.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace OnePassword.Software.Connect;

[SoftwarePackage("1password", "connect", "1.0.0")]
public sealed class OnePasswordSoftware : ISoftware<OnePasswordOptions, OnePasswordOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("1password", "connect");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "1Password Connect",
        Description = "1Password Connect external secret source implementing zero-plaintext IExternalSecretSource.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(OnePasswordSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(OnePasswordOptions).Assembly,
        ProvidedCapabilities = ["secrets.source.1password@1"],
        AllowedEgressSniHosts = ["localhost", "127.0.0.1"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.1password.connect_token",
                "1Password Connect Token",
                AllowedSniHosts: ["localhost", "127.0.0.1"]),
        ],
    };

    public static void BindOptions(OnePasswordOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSingleton<OnePasswordSettingsContributor>();
        services.AddSingleton<ISettingsContributor>(static sp => sp.GetRequiredService<OnePasswordSettingsContributor>());
        services.AddSingleton<IConnectorDescriptor>(static sp => sp.GetRequiredService<OnePasswordSettingsContributor>());
        services.AddSoftwareHttpClient<OnePasswordConnectClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("connector.1password.connect_token"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("http://localhost:8080/"));
    }
}
