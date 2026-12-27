using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using Zaneris.Software.Passenger.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger;

[SoftwarePackage("zaneris", "passenger", "1.0.0")]
public sealed class PassengerSoftware : ISoftware<PassengerOptions, PassengerOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("zaneris", "passenger");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Zaneris Passenger",
        Description = "Zaneris Passenger IDE neuron for semantic symbol search, usages, and scoped diagnostics.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(PassengerSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(PassengerOptions).Assembly,
        ProvidedCapabilities = ["ide.passenger@1"],
    };

    public static void BindOptions(PassengerOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDevStackServiceContributor, PassengerDevStackContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, PassengerSettingsContributor>());
    }
}
