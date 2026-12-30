using Google.Software.Calendar.Contracts;
using Google.Software.Calendar.Internal;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Google.Software.Calendar;

[SoftwarePackage("google", "calendar", "1.0.0")]
public sealed class GoogleCalendarSoftware : ISoftware<GoogleCalendarOptions, GoogleCalendarOptionsValidator>
{
    public const string ReadOnlyScope = "https://www.googleapis.com/auth/calendar.readonly";

    public static readonly SoftwareId PackageId = new("google", "calendar");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Google Calendar",
        Description = "Google Calendar v3 read-only OAuth connector with incremental syncToken support and meeting memory ingestion.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(GoogleCalendarSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(GoogleCalendarOptions).Assembly,
        ProvidedCapabilities = ["connector.google-calendar@1"],
        AllowedEgressSniHosts = ["www.googleapis.com", "oauth2.googleapis.com"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.google.calendar_token",
                "Google Calendar OAuth Token",
                AllowedSniHosts: ["www.googleapis.com", "oauth2.googleapis.com"]),
        ],
    };

    public static void BindOptions(GoogleCalendarOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<GoogleCalendarApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Connection("google-calendar", [ReadOnlyScope]),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://www.googleapis.com/"),
            allowedSniHosts: Descriptor.AllowedEgressSniHosts);
        services.AddSingleton(GoogleCalendarConnection.Definition);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConnectorDescriptor, GoogleCalendarConnectorDescriptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, GoogleCalendarSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, GoogleCalendarToolContributor>());
    }
}
