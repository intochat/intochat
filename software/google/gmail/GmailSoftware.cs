using Google.Software.Gmail.Contracts;
using Google.Software.Gmail.Internal;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Google.Software.Gmail;

[SoftwarePackage("google", "gmail", "1.0.0")]
public sealed class GmailSoftware : ISoftware<GmailOptions, GmailOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("google", "gmail");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Gmail",
        Description = "Gmail connector with stateful IGmailMailbox neuron emitting EmailThreadArrived signals.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GmailSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(GmailOptions).Assembly,
        ProvidedCapabilities = ["connector.gmail@1"],
        AllowedEgressSniHosts = ["gmail.googleapis.com"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.google.gmail_token",
                "Google Gmail OAuth Token",
                AllowedSniHosts: ["gmail.googleapis.com"]),
        ],
    };

    public static void BindOptions(GmailOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<GmailApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Connection("google", ["https://www.googleapis.com/auth/gmail.readonly"]),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://gmail.googleapis.com/"),
            allowedSniHosts: Descriptor.AllowedEgressSniHosts);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConnectorDescriptor, GmailConnectorDescriptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, GmailSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, GmailToolContributor>());
    }
}
