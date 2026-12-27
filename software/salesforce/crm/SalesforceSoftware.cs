using Salesforce.Software.Crm.Contracts;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using Salesforce.Software.Crm.Internal;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Salesforce.Software.Crm;

[SoftwarePackage("salesforce", "crm", "1.0.0")]
public sealed class SalesforceSoftware : ISoftware<SalesforceOptions, SalesforceOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("salesforce", "crm");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Salesforce CRM",
        Description = "Salesforce CRM connector with SOQL read-only guard and reactive CrmOpportunityStageChanged signals.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(SalesforceSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(SalesforceOptions).Assembly,
        ProvidedCapabilities = ["connector.salesforce@1"],
        AllowedEgressSniHosts = ["*.salesforce.com", "*.my.salesforce.com"],
        Secrets =
        [
            new SecretDeclaration(
                "connector.salesforce.access_token",
                "Salesforce OAuth Access Token",
                AllowedSniHosts: ["*.salesforce.com", "*.my.salesforce.com"]),
        ],
    };

    public static void BindOptions(SalesforceOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<SalesforceApiClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("connector.salesforce.access_token"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("https://login.salesforce.com/"));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConnectorDescriptor, SalesforceConnectorDescriptor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, SalesforceSettingsContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareToolContributor, SalesforceToolContributor>());
    }
}
