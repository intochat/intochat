using Google.Software.Drive.Contracts;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Google.Software.Drive;

[SoftwarePackage("google", "drive", "1.0.0")]
public sealed class GoogleDriveSoftware : ISoftware<GoogleDriveOptions, GoogleDriveOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("google", "drive");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Google Drive",
        Description = "Google Drive v3 mounted as a native IntoChat IStorage provider (storage://gdrive/).",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GoogleDriveSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(GoogleDriveOptions).Assembly,
        ProvidedCapabilities = ["storage@1"],
        AllowedEgressSniHosts = ["www.googleapis.com", "oauth2.googleapis.com"],
        Secrets =
        [
            new SecretDeclaration(
                "oauth_token",
                "Google Drive OAuth Token",
                AllowedSniHosts: ["www.googleapis.com", "oauth2.googleapis.com"]),
        ],
    };

    public static void BindOptions(GoogleDriveOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<Internal.GoogleDriveApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Connection("google", ["https://www.googleapis.com/auth/drive.readonly"]),
            resilience: HttpResilienceProfile.Standard,
            allowedSniHosts: Descriptor.AllowedEgressSniHosts);
        services.AddSingleton(Internal.GoogleConnection.Definition);
        services.AddSingleton<Internal.GoogleDriveSettingsContributor>();
        services.AddSingleton<IntoChat.Sdk.Settings.ISettingsContributor>(static sp => sp.GetRequiredService<Internal.GoogleDriveSettingsContributor>());
        services.AddSingleton<IntoChat.Sdk.Connectors.IConnectorDescriptor>(static sp => sp.GetRequiredService<Internal.GoogleDriveSettingsContributor>());
        services.AddSingleton<IntoChat.Sdk.Tools.ISoftwareToolContributor, Internal.GoogleDriveToolContributor>();
    }
}
